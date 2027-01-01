module internal Fuaran.UI.Renderer.PreparedSources

// ============================================================================
//  Fuaran — one prepared source per source object (Phase 1890 / Phase 3060).
//
//  A dashboard binds a dozen `Transform` sites to ONE source: a chart, a
//  league table and a top-N list over the same state key, or over the same
//  embedded table. Each site used to turn that source into the evaluator's
//  input on its own. For a LIVE source that is the expensive half of the whole
//  site: the store value is lifted to `JVal`, row-major rows are transposed,
//  and Core's columnar codec decodes every cell, before the evaluator sees a
//  single typed column. This module prepares each distinct source object once
//  and hands every site the same `Fuaran.Compute.Prepared` value, which
//  `DataFrame.evalPrepared` evaluates exactly as `evalPipelineInEnv` evaluates
//  the table it stands for.
//
//  THE KEY IS THE SOURCE OBJECT ITSELF, BY REFERENCE (Phase 3060). Keying
//  directly on `source` in a weak table (`ConditionalWeakTable` on .NET,
//  `WeakMap` under Fable) rather than nesting under the outer `BindingSources`
//  record identity ensures that record clones — `{ sources with Locale = ... }`,
//  `{ sources with Filters = ... }`, scoped subtrees, and subsequent MVU
//  re-renders where the table slot did not change — preserve cached `Prepared`
//  tables while retaining zero memory once the source object itself becomes
//  unreachable. A scoped subtree that rebinds a key resolves a different object
//  and prepares its own source, and a host that edits a slot stores a new value
//  rather than mutating the one a render already read — the same reference-
//  equality contract the renderers' own change detection rests on.
//
//  WHAT IS CACHED is the ANSWER, refusals included: a source that cannot be
//  read as a table refuses identically at every site, so a conversion that
//  failed once is not repeated eleven times to fail again.
// ============================================================================

open Fuaran.Core
open Fuaran.Compute

// The JavaScript arm below reads a `WeakMap`, whose `get` answers `undefined`
// for an absent key, so its `isNull` tests are load-bearing. Under Fable the
// ENTRY project's nullness setting governs the whole source graph, and the
// project-wide `<Nullable>disable</Nullable>` does not travel, so the
// suppression is file-scoped here, as in `BindingResolver.fs` and `Sanitize.fs`.
#nowarn "3261"

/// One source's answer, held by reference so a weak table can carry it
/// (`Result` is a struct).
[<AllowNullLiteral>]
type private Entry(answer: Result<Prepared, string>) =
    member _.Answer = answer

#if FABLE_COMPILER
open Fable.Core

[<Emit("new WeakMap()")>]
let private newWeakMap () : obj = jsNative

[<Emit("$0.get($1)")>]
let private weakGet (_map: obj) (_key: obj) : obj = jsNative

[<Emit("$0.set($1, $2)")>]
let private weakSet (_map: obj) (_key: obj) (_value: obj) : unit = jsNative

/// A `WeakMap` key must be an object; a primitive (a string store value) is
/// prepared afresh at each site, which costs nothing a cache could save.
[<Emit("$0 !== null && $0 !== undefined && (typeof $0 === 'object' || typeof $0 === 'function')")>]
let private isWeakKey (_key: obj) : bool = jsNative

let private entries: obj = newWeakMap ()

let private entryOf (source: obj) (make: unit -> Entry) : Entry =
    if not (isWeakKey source) then
        make ()
    else
        let held = weakGet entries source

        if isNull held then
            let fresh = make ()
            weakSet entries source (box fresh)
            fresh
        else
            unbox<Entry> held
#else
open System.Runtime.CompilerServices

let private entries = ConditionalWeakTable<obj, Entry>()

let private entryOf (source: obj) (make: unit -> Entry) : Entry =
    if isNull source || source.GetType().IsValueType then
        make ()
    else
        entries.GetValue(source, (fun _ -> make ()))
#endif

/// The prepared form of `source` via an injected `prepareTable` function
/// (Phase 3359): keeps `PreparedSources` free of static `DataFrame.prepare`
/// references under Fable while preserving per-source weak caching across
/// `BindingSources` clones and multi-site dashboards.
let prepareWith
    (prepareTable: Table -> Prepared)
    (source: obj)
    (toTable: unit -> Result<Table, string>)
    : Result<Prepared, string> =
    (entryOf source (fun () -> Entry(toTable () |> Result.map prepareTable))).Answer

#if !FABLE_COMPILER
/// The prepared form of `source`: built by `toTable` and `DataFrame.prepare`
/// the first time a site asks for this `source` object reference, and the very
/// same `Prepared` (or the very same refusal) for every later site or cloned
/// `BindingSources` record that hands in the same source object.
let prepare (source: obj) (toTable: unit -> Result<Table, string>) : Result<Prepared, string> =
    prepareWith DataFrame.prepare source toTable
#endif
