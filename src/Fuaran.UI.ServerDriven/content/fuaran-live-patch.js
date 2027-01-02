/*
 * fuaran-live-patch.js — the generic server-driven shim (Phase 152, Track B).
 *
 * The browser half of the third client tier (HTMX / LiveView / Blazor-Server-
 * shaped). It is **app-agnostic and Fuaran-agnostic**: no generated code, no
 * per-app logic, no framework — just (1) event delegation on
 * `[data-fuaran-node-id]` elements, (2) a transport that ships
 * `(nodeId, event, payload)` to the server and receives frames back, (3) a
 * `DomPatch` applier (13 primitives, addressing by `data-fuaran-node-id`),
 * and (4) a `ClientEffect` performer (clipboard / navigate / focus / download /
 * file-read). Target: a few KB minified.
 *
 * Wire contract (matches Fuaran.UI.ServerDriven F# encoders exactly; certified by
 * the specification's `server-driven/` corpus family, WIRE_FORMAT.md §33):
 *   server → client frame: { "seq": number, "patches": DomPatch[], "effects": ClientEffect[] }
 *   client → server event:  { "nodeId": string, "event": string, "payload": any, "lastSeq": number }
 *   DomPatch.kind ∈ SetAttr | RemoveAttr | SetWrapperAttr | RemoveWrapperAttr | SetText | AppendText |
 *                   SetSlotText | ReplaceFragment | InsertFragment | RemoveNode | RemoveRange |
 *                   ReorderChildren | MoveNode
 *   ClientEffect.kind ∈ WriteToClipboard | Navigate | PushState | Focus | Download | ReadFileBody
 *                     | Print | Confirm
 *
 * Transport is isolated behind a tiny adapter — `connect(onFrame, onState)` +
 * `send(event)`, the client mirror of `IFuaranLiveChannel`. The default adapter
 * is SSE-push + POST-receive; a WebSocket adapter is a drop-in (same patch core).
 *
 * UX + latency-masking quick wins (Phase 158), opt-in via attributes + reserved
 * hooks the reference CSS styles:
 *   QW1 in-flight       — the interacting node gets `data-fuaran-pending` until
 *                         its frame lands.
 *   QW2 connection      — `<html data-fuaran-disconnected>` while the stream is
 *                         down (reconnecting banner).
 *   QW3 debounce        — `data-fuaran-debounce="<ms>"` on an input batches its
 *                         input/change before sending.
 *   QW4 optimistic      — `data-fuaran-optimistic` echoes `data-fuaran-optimistic-
 *                         active` immediately on click; the server patch reconciles.
 *   QW5 focus/caret     — focus + caret + scroll survive a `ReplaceFragment`.
 */
(function (global) {
  "use strict";

  var ATTR = "data-fuaran-node-id";
  var FIELD = "data-fuaran-field"; // per-field buffer marker (form policy)
  var COMMIT = "data-fuaran-commit"; // explicit per-field flush trigger (Apply)

  // ── DOM addressing (per-root Map<string, Element> index) ────────────────
  var nodeIndex = new Map();
  var sharedTemplate = null;
  var sharedRange = null;

  function inDoc(el) {
    if (!el) return false;
    if (typeof el.isConnected === "boolean") return el.isConnected;
    var root = document && document.documentElement;
    for (var cur = el; cur; cur = cur.parentNode) if (cur === root) return true;
    return false;
  }
  function indexSubtree(el) {
    if (!el) return;
    if (el.hasAttribute && el.hasAttribute(ATTR)) {
      var id = el.getAttribute(ATTR);
      if (id !== null) nodeIndex.set(id, el);
    }
    if (el.querySelectorAll) {
      var all = el.querySelectorAll("[" + ATTR + "]");
      for (var i = 0; i < all.length; i++) {
        var cid = all[i].getAttribute(ATTR);
        if (cid !== null) nodeIndex.set(cid, all[i]);
      }
    }
  }
  function unindexSubtree(el) {
    if (!el) return;
    if (el.hasAttribute && el.hasAttribute(ATTR)) {
      var id = el.getAttribute(ATTR);
      if (id !== null && nodeIndex.get(id) === el) nodeIndex.delete(id);
    }
    if (el.querySelectorAll) {
      var all = el.querySelectorAll("[" + ATTR + "]");
      for (var i = 0; i < all.length; i++) {
        var cid = all[i].getAttribute(ATTR);
        if (cid !== null && nodeIndex.get(cid) === all[i]) nodeIndex.delete(cid);
      }
    }
  }
  function rebuildIndex() {
    nodeIndex.clear();
    if (typeof document !== "undefined" && document.documentElement) indexSubtree(document.documentElement);
  }
  rebuildIndex();

  function byId(nodeId) {
    var cached = nodeIndex.get(nodeId);
    if (cached) {
      if (inDoc(cached) && cached.getAttribute(ATTR) === nodeId) return cached;
      nodeIndex.delete(nodeId);
    }
    // Real Fuaran nodes address by data-fuaran-node-id; form fields are not
    // nodes but are addressable sub-parts (the Phase 156 field-error patch +
    // the buffer harvest target them by data-fuaran-field) — fall back to it.
    var found = document.querySelector("[" + ATTR + '="' + cssEscape(nodeId) + '"]');
    if (found) {
      nodeIndex.set(nodeId, found);
      return found;
    }
    return document.querySelector("[" + FIELD + '="' + cssEscape(nodeId) + '"]');
  }
  // A node's marker sits on its WRAPPER; what the node renders is the wrapper's
  // first element child, its BODY, with the tooltip hint (when it has one) after
  // it. A granular patch writes the body: `textContent` on the wrapper would
  // erase both. A form field is its own target.
  function bodyOf(el) {
    return (el.hasAttribute(ATTR) && el.firstElementChild) || el;
  }
  function byField(fieldId) {
    return document.querySelector("[" + FIELD + '="' + cssEscape(fieldId) + '"]');
  }
  // Read one buffered field's live DOM value as a wire-shaped value (the DOM IS
  // the client-side buffer — policy (b)). Number/range → num-or-null, checkbox →
  // bool, everything else → its string value.
  function fieldValue(el) {
    if (!el) return null;
    if (el.type === "checkbox") return el.checked;
    if (el.type === "number" || el.type === "range") return el.value === "" ? null : parseFloat(el.value);
    return el.value;
  }
  // Harvest every buffered field within `container`, keyed by field id — the
  // flush payload the server resolves field commits + onSubmit against.
  function harvestFields(container) {
    var out = {};
    var fs = container.querySelectorAll("[" + FIELD + "]");
    for (var i = 0; i < fs.length; i++) out[fs[i].getAttribute(FIELD)] = fieldValue(fs[i]);
    return out;
  }
  function cssEscape(s) {
    return (global.CSS && global.CSS.escape) ? global.CSS.escape(s) : String(s).replace(/["\\]/g, "\\$&");
  }
  // The fuaran-node children of `el` (its descendant elements carrying the
  // marker whose nearest marked ancestor is `el`).
  function fuaranChildren(el) {
    var all = el.querySelectorAll("[" + ATTR + "]");
    var out = [];
    for (var i = 0; i < all.length; i++) {
      if (closestMarked(all[i].parentElement) === el) out.push(all[i]);
    }
    return out;
  }
  function closestMarked(el) {
    while (el && !el.hasAttribute(ATTR)) el = el.parentElement;
    return el;
  }
  function parseFragment(html) {
    var t = sharedTemplate || (sharedTemplate = document.createElement("template"));
    t.innerHTML = html.trim();
    var content = t.content || t;
    var el = content.firstElementChild;
    if (el && el.remove) el.remove();
    t.innerHTML = "";
    return el;
  }

  // ── UX quick-win hooks (Phase 158) ───────────────────────────────────────
  var PENDING = "data-fuaran-pending";
  var OPTIMISTIC = "data-fuaran-optimistic";
  var OPTIMISTIC_ACTIVE = "data-fuaran-optimistic-active";

  function markPending(el) { if (el) el.setAttribute(PENDING, ""); }   // QW1
  function clearTransient() {                                          // QW1 + QW4
    var p = document.querySelectorAll("[" + PENDING + "],[" + OPTIMISTIC_ACTIVE + "]");
    for (var i = 0; i < p.length; i++) {
      p[i].removeAttribute(PENDING);
      p[i].removeAttribute(OPTIMISTIC_ACTIVE);
    }
  }
  var connected = false;
  function setConnectionState(isConnected) {                          // QW2
    connected = !!isConnected;
    var root = document.documentElement;
    if (connected) root.removeAttribute("data-fuaran-disconnected");
    else root.setAttribute("data-fuaran-disconnected", "");
  }

  // QW5 — capture/restore focus + caret + scroll around a fragment swap so a
  // ReplaceFragment that contains the focused field doesn't drop the user's place.
  function captureFocus(container) {
    var a = document.activeElement;
    if (!a || !(container === a || container.contains(a))) return null;
    var marked = closestMarked(a);
    var saved = { id: marked && marked.getAttribute(ATTR), markedIsActive: marked === a };
    try { saved.scrollTop = a.scrollTop; saved.scrollLeft = a.scrollLeft; } catch (_) {}
    try { if (a.selectionStart != null) { saved.selStart = a.selectionStart; saved.selEnd = a.selectionEnd; } } catch (_) {}
    return saved;
  }
  function restoreFocus(saved) {
    if (!saved || !saved.id) return;
    var el = byId(saved.id);
    if (!el) return;
    var target = saved.markedIsActive ? el : (el.querySelector("input,textarea,select,button,[tabindex]") || el);
    try { target.focus(); } catch (_) {}
    if (saved.selStart != null && target.setSelectionRange) {
      try { target.setSelectionRange(saved.selStart, saved.selEnd); } catch (_) {}
    }
    if (saved.scrollTop != null) { try { target.scrollTop = saved.scrollTop; target.scrollLeft = saved.scrollLeft; } catch (_) {} }
  }

  // QW5 for a MOVE — relocate the live element so its identity, focus, caret and
  // scroll survive (MoveNode, ReorderChildren). A plain insertBefore/appendChild
  // is a removal and an insertion: the browser drops focus and resets the moved
  // element's scroll. `moveBefore`, the state-preserving move, keeps all of it;
  // where a browser has none, the focused element, its caret and scroll, and the
  // moved element's own scroll are put back. (Fallback limit: the scroll of a
  // non-focused DESCENDANT of the moved element is not restored.)
  function moveInto(parent, el, before) {
    if (parent.moveBefore) {
      try { parent.moveBefore(el, before || null); return; } catch (_) {}
    }
    var a = document.activeElement;
    var held = a && (a === el || el.contains(a)) ? a : null;
    var sel = null, aTop = 0, aLeft = 0;
    if (held) {
      try { if (held.selectionStart != null) sel = [held.selectionStart, held.selectionEnd]; } catch (_) {}
      aTop = held.scrollTop; aLeft = held.scrollLeft;
    }
    var top = el.scrollTop, left = el.scrollLeft;
    parent.insertBefore(el, before || null);
    el.scrollTop = top; el.scrollLeft = left;
    if (held) {
      try { held.focus(); } catch (_) {}
      if (sel && held.setSelectionRange) { try { held.setSelectionRange(sel[0], sel[1]); } catch (_) {} }
      held.scrollTop = aTop; held.scrollLeft = aLeft;
    }
  }

  // ── DomPatch applier ────────────────────────────────────────────────────
  function applyPatch(p) {
    switch (p.kind) {
      case "SetAttr": { var e = byId(p.nodeId); if (e) bodyOf(e).setAttribute(p.name, p.value); break; }
      case "RemoveAttr": { var e = byId(p.nodeId); if (e) bodyOf(e).removeAttribute(p.name); break; }
      case "SetWrapperAttr": { var e = byId(p.nodeId); if (e) e.setAttribute(p.name, p.value); break; }
      case "RemoveWrapperAttr": { var e = byId(p.nodeId); if (e) e.removeAttribute(p.name); break; }
      case "SetText": { var e = byId(p.nodeId); if (e) bodyOf(e).textContent = p.text; break; }
      case "AppendText": {
        var e = byId(p.nodeId);
        if (e && p.delta) {
          var b = bodyOf(e);
          if (b.lastChild && b.lastChild.nodeType === 3) b.lastChild.appendData(p.delta);
          else if (document.createTextNode) b.appendChild(document.createTextNode(p.delta));
          else b.textContent = (b.textContent || "") + p.delta;
        }
        break;
      }
      case "SetSlotText": {
        var e = byId(p.nodeId);
        if (e && p.slot === "heading") {
          var b = bodyOf(e);
          var h = b && b.firstElementChild;
          if (h && !h.hasAttribute(ATTR) && (h.tagName === "HEADER" || h.tagName === "SUMMARY")) {
            h.textContent = p.text;
          }
        }
        break;
      }
      case "ReplaceFragment": {
        var e = byId(p.nodeId);
        var frag = parseFragment(p.html);
        if (e && frag) {
          var saved = captureFocus(e); // QW5 — preserve focus/caret/scroll
          unindexSubtree(e);
          e.replaceWith(frag);
          indexSubtree(frag);
          restoreFocus(saved);
        }
        break;
      }
      case "InsertFragment": {
        var parent = byId(p.parentId);
        var frag = parseFragment(p.html);
        if (!parent || !frag) break;
        var kids = fuaranChildren(parent);
        if (p.position >= kids.length || kids.length === 0) {
          (kids.length ? kids[kids.length - 1].parentElement : parent).appendChild(frag);
        } else {
          kids[p.position].parentElement.insertBefore(frag, kids[p.position]);
        }
        indexSubtree(frag);
        break;
      }
      case "RemoveNode": {
        var e = byId(p.nodeId);
        if (e) {
          unindexSubtree(e);
          e.remove();
        }
        break;
      }
      case "RemoveRange": {
        var parent = byId(p.parentId);
        if (!parent || !(p.count > 0) || p.start < 0) break;
        var kids = fuaranChildren(parent);
        if (p.start >= kids.length) break;
        var end = Math.min(kids.length, p.start + p.count);
        for (var ri = p.start; ri < end; ri++) unindexSubtree(kids[ri]);
        var first = kids[p.start], last = kids[end - 1], holder = first.parentElement;
        if (
          p.start === 0 &&
          end === kids.length &&
          holder &&
          holder.children &&
          holder.children.length === kids.length &&
          (!holder.childNodes || holder.childNodes.length === kids.length)
        ) {
          holder.textContent = "";
        } else if (holder && last.parentElement === holder && document.createRange) {
          var range = sharedRange || (sharedRange = document.createRange());
          range.setStartBefore(first);
          range.setEndAfter(last);
          range.deleteContents();
          if (document.documentElement) {
            range.setStart(document.documentElement, 0);
            range.collapse(true);
          }
        } else {
          for (var rj = p.start; rj < end; rj++) kids[rj].remove();
        }
        break;
      }
      case "MoveNode": {
        // Relocate the LIVE element (identity-preserving — focus / scroll / state survive).
        var e = byId(p.nodeId);
        var parent = byId(p.newParentId);
        if (!e || !parent) break;
        var kids = fuaranChildren(parent).filter(function (k) { return k !== e; });
        if (p.position >= kids.length || kids.length === 0) moveInto(parent, e, null);
        else moveInto(kids[p.position].parentElement, e, kids[p.position]);
        break;
      }
      case "ReorderChildren": {
        var parent = byId(p.parentId);
        if (!parent) break;
        // Move each id to the end in target order — the existing node moves, so
        // order is fixed without re-render (identity, focus and scroll preserved).
        for (var i = 0; i < p.orderedIds.length; i++) {
          var child = byId(p.orderedIds[i]);
          if (child) moveInto(child.parentElement, child, null);
        }
        break;
      }
    }
  }
  var applying = false;
  var pendingPatches = [];
  function applyPatches(patches) {
    if (!patches || !patches.length) return;
    if (applying) {
      pendingPatches.push(patches);
      return;
    }
    applying = true;
    try {
      var queue = patches;
      while (queue) {
        for (var i = 0; i < queue.length; i++) applyPatch(queue[i]);
        queue = pendingPatches.length ? pendingPatches.shift() : null;
      }
    } finally {
      pendingPatches.length = 0;
      applying = false;
    }
  }

  // ── ClientEffect performer ──────────────────────────────────────────────
  //
  // Phase 1537 — the last event this shim dispatched, so a `Confirm` answer can
  // re-deliver it. See the `Confirm` case for why that is the correlation and
  // what a different transport owes instead.
  var lastDispatch = null;

  function performEffect(fx, send) {
    switch (fx.kind) {
      case "WriteToClipboard":
        if (global.navigator && navigator.clipboard) navigator.clipboard.writeText(fx.text);
        break;
      case "Navigate":
        // Phase 1536 — `target` rides only when it is "Blank" (omitted at
        // "Self"), so a pre-1536 instruction takes the first branch unchanged.
        //
        // `noopener,noreferrer` is not decoration. Without noopener the opened
        // document holds a live handle back into this page through
        // window.opener; without noreferrer the destination is told where the
        // reader came from. The server has already resolved and floor-checked
        // the route — this side performs, it does not judge — but this pair is
        // a property of the OPENING, so it can only be discharged here.
        if (fx.target === "Blank") global.open(fx.route, "_blank", "noopener,noreferrer");
        else global.location.href = fx.route;
        break;
      case "PushState":
        // In-place navigation (Phase 157): update the URL bar + history WITHOUT
        // a reload; the tree swap rode the accompanying DomPatches.
        if (global.history && history.pushState) history.pushState({ fuaranRoute: fx.route }, "", fx.route);
        break;
      case "Focus": { var e = byId(fx.nodeId); if (e) e.focus(); break; }
      case "Confirm": {
        // Phase 1537 — ask, and send the ANSWER back. What this instruction
        // does NOT carry is the point: the server told us what to ask and
        // nothing about what a yes will do, so there is nothing here to
        // perform. We answer; the server decides what the answer means, under
        // the same dispatch gate it applies to every other action.
        //
        // The answer rides the ORIGINATING event, re-delivered with two extra
        // payload members. That is why no new event name is admitted anywhere:
        // the server re-validates it exactly as it validated the first
        // delivery, and re-resolves the same action from its own tree.
        //
        // `lastDispatch` is the event that produced this frame. Effects arrive
        // in the frame answering the dispatch that raised them, and this shim
        // marks an element pending for the duration of its turn, so the most
        // recent dispatch is the originating one. A transport with a different
        // concurrency model must correlate the frame to its request rather
        // than assume this.
        var origin = lastDispatch;
        if (!origin) break;
        var accepted = global.confirm ? global.confirm(fx.prompt) : false;
        var answerPayload = {};
        for (var k in origin.payload) if (Object.prototype.hasOwnProperty.call(origin.payload, k))
          answerPayload[k] = origin.payload[k];
        answerPayload.confirmToken = fx.token;
        answerPayload.confirmAccepted = accepted;
        send({ nodeId: origin.nodeId, event: origin.event, payload: answerPayload });
        break;
      }
      case "Download": {
        var a = document.createElement("a");
        a.href = fx.url; a.download = fx.name || "";
        document.body.appendChild(a); a.click(); a.remove();
        break;
      }
      case "ReadFileBody": {
        // Phase 1648 — RESOLVE TO THE CONTROL'S OWN `<input type=file>`.
        //
        // `byId` answers with the element carrying the node marker, and for a
        // FileUpload that is the WRAPPER — a `<label class="fuaran-file-upload">`
        // on both SSR hosts. A `<label>` has no `files`, so `input.files` was
        // `undefined`, the guard below took it as "nothing selected", and the
        // shim broke out returning nothing and saying nothing: a server-driven
        // host could not read an uploaded file AT ALL, and the symptom was a
        // continuation that never fired rather than an error anybody could
        // attribute.
        //
        // The descent is one level and is the same input every other route
        // writes into — the reader's own pick, and the drop / paste ingest,
        // which sets `input.files` on this element — so one resolution serves
        // every way a file arrives.
        //
        // `type="file"` rather than a class, and it STAYS that way now that the
        // two hosts agree. Until Phase 1674 they did not: the client renderer
        // emitted `fuaran-file-upload-input` and the server `-control` on the
        // same element, and a shim keyed off either would have worked against one
        // host and failed silently against the other. The divergence is closed;
        // the posture is kept, because the input TYPE is the thing both hosts
        // must agree on -- it is what makes the control a file control at all -
        // and this resolution does not become wrong if a third host arrives with
        // its own vocabulary.
        var host = byId(fx.nodeId);
        var input =
          host && host.files ? host : host && host.querySelector ? host.querySelector('input[type="file"]') : null;
        if (!input) {
          // REFUSE LOUDLY. This is a host/markup defect — the effect named a
          // node that is not a file control, or is not in the document — and it
          // is not recoverable here. Silence was the actual defect: the shim
          // did exactly this and the only observable was an absence.
          if (global.console && global.console.error) {
            global.console.error(
              "[fuaran-live] ReadFileBody: no <input type=\"file\"> reachable from node '" +
                fx.nodeId +
                "'" +
                (host ? " (the node resolved to a <" + (host.tagName || "?").toLowerCase() + "> with no file input inside it)" : " (the node is not in the document)") +
                ". The continuation will not fire."
            );
          }
          break;
        }
        // A resolved input with no selection is the ORDINARY case (the reader
        // has not picked anything yet) and stays quiet — that is the one
        // outcome the old silence was right about.
        var file = input.files && input.files[0];
        if (!file) break;
        var reader = new FileReader();
        // Phase 1548 — report the selection's shape alongside the body. The
        // upload node may declare `maxBytes` / `maxFiles`, and the G1 gate
        // measures the reported figures against them before the continuation
        // dispatches anything. Reported, not enforced here: the shim holds no
        // ceiling (the SSR marker records only THAT one was declared, never
        // which), so the declaration is enforced where the decoded tree is.
        var count = input.files.length;
        var size = file.size;
        reader.onload = function () {
          // Round-trip the body back as a LiveEvent the server's ReadFileBody
          // continuation consumes.
          send({ nodeId: fx.nodeId, event: "file-read", payload: { encoding: fx.encoding, body: reader.result, size: size, count: count } });
        };
        if (fx.encoding === "Text") reader.readAsText(file);
        else reader.readAsDataURL(file); // Base64 / DataUrl both via data URL
        break;
      }
    }
  }
  function performEffects(effects, send) {
    if (effects) for (var i = 0; i < effects.length; i++) performEffect(effects[i], send);
  }

  // ── Event delegation ────────────────────────────────────────────────────
  // Forward DOM events on marked elements to the server as LiveEvents. The
  // server resolves the node's Action/onChange/onSubmit by (nodeId, event).
  function payloadFor(el, target, type) {
    if (type === "submit") {
      // Form flush (policy b): the buffered field values never round-tripped per
      // keystroke — harvest them all now, keyed by field id, as the submit
      // payload the server resolves field commits + onSubmit against.
      return harvestFields(el);
    }
    if (type === "change" || type === "input") {
      var payload;
      if (target.type === "checkbox") payload = { checked: target.checked };
      else payload = { value: target.value };
      // Filter-control changes: the server renderer marks each filter control
      // (or its segmented fieldset) with data-filter-name; the server-side
      // Filters resolution is name-addressed (one Filters node, many filters)
      // — bridge the changed filter's name across as `payload.name`.
      var named = target.closest && target.closest("[data-filter-name]");
      if (named) payload.name = named.getAttribute("data-filter-name");
      return payload;
    }
    if (type === "click" && target.closest) {
      // Phase 3341 — secondary action menu item clicks (`ButtonSpec.menu`):
      // bridge `data-menu-index` as `payload.menuIndex` (and flush any
      // `data-fuaran-commit` field on the same button), closing the enclosing
      // `<details class="fuaran-button-menu">` disclosure.
      var menuBtn = target.closest("[data-menu-index]");
      if (menuBtn) {
        var menuDetails = menuBtn.closest("details.fuaran-button-menu");
        if (menuDetails) menuDetails.open = false;
        var mp = { menuIndex: parseInt(menuBtn.getAttribute("data-menu-index"), 10) };
        var menuCommit = target.closest("[" + COMMIT + "]");
        if (menuCommit) {
          var mfid = menuCommit.getAttribute(COMMIT);
          mp[mfid] = fieldValue(byField(mfid));
        }
        return mp;
      }
      // Explicit per-field flush ("Apply" — the OnCommitAction analogue): the
      // button carries data-fuaran-commit="<fieldId>"; harvest just that
      // buffered field so the server's Action.CommitLocal can commit it.
      var commit = target.closest("[" + COMMIT + "]");
      if (commit) {
        var fid = commit.getAttribute(COMMIT);
        var cp = {};
        cp[fid] = fieldValue(byField(fid));
        return cp;
      }
      // Tab-header clicks: the server renderer marks each tab button with
      // data-tab-index, and the server-side Tabs action resolution needs
      // `payload.index` — bridge the clicked tab's index across.
      var tab = target.closest("[data-tab-index]");
      if (tab) return { index: parseInt(tab.getAttribute("data-tab-index"), 10) };
      // Step-header clicks: same bridge for the stepper's data-step-index —
      // the server-side Stepper resolution reads `payload.index`.
      var step = target.closest("[data-step-index]");
      if (step) return { index: parseInt(step.getAttribute("data-step-index"), 10) };
      // Segmented-filter option clicks (the horizontal radiogroup's buttons):
      // bridge the option's value + the owning filter's name — the server-side
      // Filters resolution reads `payload.name` + `payload.value`.
      var filterOpt = target.closest("[data-filter-value]");
      if (filterOpt) {
        var group = filterOpt.closest("[data-filter-name]");
        return {
          value: filterOpt.getAttribute("data-filter-value"),
          name: group ? group.getAttribute("data-filter-name") : null
        };
      }
      // Disclosure summary clicks: <details> flips `open` AFTER dispatch (the
      // toggle is the click's default action), so `!open` here is the state
      // the user is switching to. Server-side Disclosure resolution reads
      // `payload.open`, and a bare click toggles the server tree's open state;
      // sending the target explicitly keeps the two in step when they differ.
      var summary = target.closest("summary");
      var details = summary && summary.closest("details");
      if (details) return { open: !details.open };
    }
    return {};
  }
  function wireDelegation(send, getSeq) {
    var debounceTimers = {};

    function dispatch(el, type, target) {
      markPending(el); // QW1
      if (type === "click" && el.hasAttribute(OPTIMISTIC)) el.setAttribute(OPTIMISTIC_ACTIVE, ""); // QW4
      lastDispatch = {
        nodeId: el.getAttribute(ATTR),
        event: type,
        payload: payloadFor(el, target, type)
      };
      var ack = send({
        nodeId: lastDispatch.nodeId,
        event: lastDispatch.event,
        payload: lastDispatch.payload,
        lastSeq: getSeq()
      });
      // Clear THIS element's pending mark when the server acknowledges the
      // event (or the POST fails). Without this, an event that produces no
      // patch frame — a rejected noise click, a no-op fold — left the mark
      // (and its `pointer-events: none` styling) in place FOREVER: one click
      // into a form field greyed the form and made its own submit button
      // unclickable, cascading the same dead grey up the ancestor chain as
      // each blocked click landed one node higher. Pending now means
      // "in flight": milliseconds for a no-op, the full turn for a real one
      // (where the anti-double-dispatch lock is exactly what QW1 wanted).
      // A frame that re-renders the node meanwhile already cleared it
      // (`clearTransient`); removing from a detached old node is harmless.
      if (ack && ack.then) {
        var clear = function () {
          el.removeAttribute(PENDING);
          el.removeAttribute(OPTIMISTIC_ACTIVE);
        };
        ack.then(clear, clear);
      }
    }

    ["click", "change", "input", "submit"].forEach(function (type) {
      document.addEventListener(type, function (ev) {
        var el = closestMarked(ev.target);
        if (!el) return;
        if (type === "submit") ev.preventDefault();
        // Policy (b): a buffered form field's change/input is NOT sent — its
        // live DOM value is the client-side buffer; the server sees it only on
        // the flush (submit / Apply). (Filter inputs round-trip; they carry
        // data-filter-name, not data-fuaran-field, so they're unaffected.)
        if ((type === "change" || type === "input") && ev.target.closest && ev.target.closest("[" + FIELD + "]"))
          return;
        // Phase 3341: opening/closing `<details class="fuaran-button-menu">` via its
        // `<summary>` trigger is pure local menu disclosure, never a server event.
        if (type === "click" && ev.target.closest) {
          var btnMenuSummary = ev.target.closest("summary");
          if (btnMenuSummary && btnMenuSummary.closest("details.fuaran-button-menu")) return;
        }
        // QW3 — declarative debounce on input/change.
        var ms = (type === "input" || type === "change") ? parseInt(el.getAttribute("data-fuaran-debounce"), 10) : NaN;
        if (ms > 0) {
          var key = el.getAttribute(ATTR) + ":" + type;
          var target = ev.target;
          clearTimeout(debounceTimers[key]);
          debounceTimers[key] = setTimeout(function () { dispatch(el, type, target); }, ms);
        } else {
          dispatch(el, type, ev.target);
        }
      });
    });
    // Back/forward (Phase 157): forward a `popstate` LiveEvent carrying the route
    // so the server swaps the tree to match. Not node-addressed — the server
    // routing layer handles it outside the per-node G1 gate.
    global.addEventListener("popstate", function () {
      send({
        nodeId: "",
        event: "popstate",
        payload: { route: global.location.pathname + global.location.search },
        lastSeq: getSeq()
      });
    });
  }

  // ── Transport adapter (SSE-push + POST-receive; the default) ─────────────
  // The client mirror of IFuaranLiveChannel: connect(onFrame) + send(event).
  // A WebSocket adapter is a drop-in — only this object changes; the patch /
  // effect / delegation core above is transport-identical.
  // This page's own tab id (Phase 1928). The correlation cookie is per-origin,
  // so without it every tab of a browser shares one stream and the last tab
  // opened receives every tab's events. Minted once per page load — never
  // stored, so a duplicated tab cannot inherit another tab's id — and sent on
  // the stream (query: EventSource cannot set a header) and on every event.
  var pageTabId = null;
  function tabId() {
    if (pageTabId === null) {
      var c = global.crypto;
      pageTabId = c && c.randomUUID
        ? c.randomUUID().replace(/-/g, "")
        : Math.random().toString(36).slice(2) + Date.now().toString(36);
    }
    return pageTabId;
  }
  function withTab(url) {
    return url + (url.indexOf("?") < 0 ? "?" : "&") + "tab=" + encodeURIComponent(tabId());
  }

  // ── Heartbeat / liveness (Phase 3361) ───────────────────────────────────
  // Stated multiple of the heartbeat interval after which silence is treated as
  // a lost connection (matches `LiveLimits.heartbeatMissMultiplier` = 3, i.e.,
  // 90 s at the 30 s server default).
  //
  // Browser `EventSource` silently discards SSE comment lines (`: heartbeat\n\n`)
  // without firing any JS event, and browser `WebSocket` replies to RFC 6455
  // Ping (`0x9`) with Pong (`0xA`) beneath `onmessage`. Therefore the watchdog
  // only arms when `config.heartbeatIntervalMs > 0` is explicitly configured
  // for a transport/adapter that surfaces heartbeats to JS — preventing false
  // disconnects on healthy quiet streams receiving comment/control heartbeats.
  var HEARTBEAT_MISS_MULTIPLIER = 3;
  var DEFAULT_HEARTBEAT_INTERVAL_MS = 30000;

  function isHeartbeatFrame(frame) {
    if (frame == null) return true;
    if (typeof frame === "string") {
      var trimmed = frame.trim();
      return trimmed === "" || trimmed.charAt(0) === ":";
    }
    if (typeof frame !== "object") return false;
    return (
      frame.kind === "heartbeat" ||
      frame.kind === "ping" ||
      frame.type === "heartbeat" ||
      frame.type === "ping" ||
      frame.heartbeat === true
    );
  }

  function sseAdapter(config) {
    var lastSeq = 0;
    return {
      connect: function (onFrame, onState, onHeartbeat) {
        var closed = false;
        var es = null;
        function openStream() {
          es = new EventSource(withTab(config.streamUrl));
          es.onopen = function () { if (onState) onState(true); }; // QW2
          es.addEventListener("patch", function (e) {
            var frame = JSON.parse(e.data);
            if (frame.seq != null) lastSeq = frame.seq; // EventSource also tracks Last-Event-ID
            onFrame(frame);
          });
          es.addEventListener("heartbeat", function () {
            if (onHeartbeat) onHeartbeat();
          });
          // EventSource auto-reconnects + replays Last-Event-ID; surface the gap.
          es.onerror = function () { if (onState) onState(false); }; // QW2
          var origClose = es.close ? es.close.bind(es) : function () {};
          es.close = function () {
            closed = true;
            return origClose();
          };
          es.reconnect = function () {
            if (closed) return null;
            try { origClose(); } catch (_) {}
            if (onState) onState(false);
            return openStream();
          };
          return es;
        }
        return openStream();
      },
      send: function (event) {
        // Returns the POST's promise so `dispatch` can clear the pending mark
        // on acknowledgement — by the 204 the server has fully processed the
        // event (frames were already pushed on the stream). An adapter that
        // cannot report acknowledgement may return nothing; pending then
        // clears only on the next inbound frame (the pre-ack behaviour).
        return fetch(config.sendUrl, {
          method: "POST",
          headers: { "Content-Type": "application/json", "X-Fuaran-Tab": tabId() },
          body: JSON.stringify(event),
          credentials: "same-origin"
        });
      },
      getSeq: function () { return lastSeq; }
    };
  }

  // ── Boot ────────────────────────────────────────────────────────────────
  // start() is restartable: hosts that swap the live tree per page state call
  // it repeatedly, so close the previous stream, point at the new transport,
  // and wire the document-level delegation exactly once — forwarding events
  // to the CURRENT adapter (re-wiring would send each event N times).
  var current = null; // { adapter, stream, stopWatchdog }
  var delegationWired = false;

  function start(config, adapterFactory) {
    rebuildIndex();
    var adapter = (adapterFactory || sseAdapter)(config);
    var send = function (event) { if (current) return current.adapter.send(event); };
    if (current && current.stopWatchdog) {
      current.stopWatchdog();
    }
    if (current && current.stream && current.stream.close) {
      try { current.stream.close(); } catch (_) {}
    }

    var hbInterval = config && config.heartbeatIntervalMs > 0 ? config.heartbeatIntervalMs : 0;
    var hbMult = config && config.heartbeatMissMultiplier > 0 ? config.heartbeatMissMultiplier : HEARTBEAT_MISS_MULTIPLIER;
    var hbTimeout = hbInterval > 0 ? hbInterval * hbMult : 0;
    var watchdog = null;
    var stopped = false;

    function clearWatchdog() {
      if (watchdog !== null) {
        clearTimeout(watchdog);
        watchdog = null;
      }
    }
    function stopWatchdog() {
      stopped = true;
      clearWatchdog();
    }
    function onMissedHeartbeat() {
      watchdog = null;
      if (stopped) return;
      setConnectionState(false);
      if (current && current.stream) {
        if (typeof current.stream.reconnect === "function") {
          current.stream = current.stream.reconnect() || current.stream;
        } else if (typeof current.stream.close === "function") {
          try { current.stream.close(); } catch (_) {}
        }
      }
    }
    function armWatchdog() {
      clearWatchdog();
      if (!stopped && hbTimeout > 0) {
        watchdog = setTimeout(onMissedHeartbeat, hbTimeout);
      }
    }
    function handleState(isConnected) {
      setConnectionState(isConnected);
      if (isConnected) armWatchdog();
      else clearWatchdog();
    }
    function handleHeartbeat() {
      if (connected) armWatchdog();
    }
    function handleFrame(frame) {
      if (isHeartbeatFrame(frame)) {
        handleHeartbeat();
        return;
      }
      if (connected) armWatchdog();
      applyPatches(frame.patches);
      performEffects(frame.effects, send);
      clearTransient(); // QW1/QW4 — the frame resolved the in-flight interaction
    }

    var stream = adapter.connect(handleFrame, handleState, handleHeartbeat);
    current = { adapter: adapter, stream: stream, stopWatchdog: stopWatchdog };
    if (!delegationWired) {
      wireDelegation(send, function () { return current ? current.adapter.getSeq() : 0; });
      delegationWired = true;
    }
    return adapter;
  }

  // Public surface — exposed for hosts that wire transport explicitly, and for
  // a WebSocket (or test) adapter to reuse the patch/effect core.
  global.FuaranLive = {
    start: start,
    sseAdapter: sseAdapter,
    applyPatches: applyPatches,
    applyPatch: applyPatch,
    performEffects: performEffects,
    isHeartbeatFrame: isHeartbeatFrame,
    HEARTBEAT_MISS_MULTIPLIER: HEARTBEAT_MISS_MULTIPLIER,
    DEFAULT_HEARTBEAT_INTERVAL_MS: DEFAULT_HEARTBEAT_INTERVAL_MS,

    // ── What an inspecting relay peer may read (DEVTOOLS_RELAY relay@1.4) ──
    //
    // This page holds NO TREE. The session tree lives on the server and this
    // shim applies pushed patches to the DOM, so a relay page peer over it
    // declares `treeSource: "upstream"` (DEVTOOLS_RELAY section 6.5) and
    // advertises `read.renderedDom` alone — the one read that asks the rendered
    // element a geometry question rather than asking the tree.
    //
    // These two members are the peer's INPUTS, published deliberately rather
    // than inferred. Before them a peer had to key off this global merely
    // EXISTING and read the QW2 styling attribute on <html>, which made a
    // reconnecting-banner hook load-bearing for a protocol decision; either
    // could have been renamed by someone with every reason to think it was
    // presentation. Naming them here is what makes the coupling a contract.
    //
    // What is deliberately NOT here is a tree. A peer MUST NOT answer a tree
    // read by encoding a tree reconstructed from the patches this shim has
    // applied (section 6.5 rule 2, section 7.7 rule 1): that would carry the
    // shim's idea of the tree rather than the host's, and no client could
    // detect that it had received one. There is nothing to expose that would
    // not be that.
    treeSource: "upstream",

    // Whether the stream to the side holding the tree is up, RIGHT NOW.
    //
    // This is what lets a peer raise `UPSTREAM_UNAVAILABLE` (section 9.3) with
    // no correlated response leg at all: the class is restricted to the case
    // the peer can assert — the request never left — and "no channel is
    // established" is a fact held locally, needing no answer from anywhere.
    // Never a promise that a dispatched request will be answered, which is a
    // different claim and one this shim cannot make.
    isConnected: function () { return connected; }
  };

  // Auto-start when the host supplies config via a <script data-fuaran-live-*>
  // tag: <script src="fuaran-live-patch.js"
  //              data-fuaran-live-stream="/live/stream"
  //              data-fuaran-live-send="/live/event"></script>
  if (document.currentScript) {
    var s = document.currentScript;
    var stream = s.getAttribute("data-fuaran-live-stream");
    var sendUrl = s.getAttribute("data-fuaran-live-send");
    if (stream && sendUrl) {
      var hbAttr = parseInt(s.getAttribute("data-fuaran-live-heartbeat-ms"), 10);
      var bootConfig = { streamUrl: stream, sendUrl: sendUrl };
      if (hbAttr > 0) bootConfig.heartbeatIntervalMs = hbAttr;
      var go = function () { start(bootConfig); };
      if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", go);
      else go();
    }
  }
})(typeof window !== "undefined" ? window : this);
