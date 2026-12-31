# Fuaran.UI.AiWire

The **minimal portable substrate for talking to an AI provider** — the part a Fuaran host needs in
order to build a provider request body, read the response, and hand the bytes to whatever HTTP
machinery the host already has.

It is deliberately small, and deliberately *not* an SDK. There is no client, no retry loop, no
streaming parser, no credential store and no provider registry. What ships is the four things a
provider mapping cannot be written without:

| | |
|---|---|
| `JsonValue` | A JSON value model whose numbers keep **the digits they were written with** and whose objects preserve **insertion order**, with total `option`-returning accessors that never throw. |
| `JsonHost` | `serialize`, `parse` and `escape` — one writer and one parser, the same F# on every host. `JsonText.tryParse` is the parse that says why a text was refused. |
| `Contract` | The provider value types: messages (text and multimodal), tool calls and results, tool definitions, token usage, the response record, capability flags, and a closed `AIProviderError` vocabulary. |
| `IHttpTransport` | A one-method egress seam over host-agnostic `HttpRequest` / `HttpResponse` records. |

`FSharp.Core` and `Fuaran.Core.Wire` are the only dependencies. `Fuaran.Core.Wire` is FSharp.Core-only and
Fable-clean; the `jnum` builder uses its finite float layout alone, so a float becomes the same digits on both
hosts. No `System.Net.Http`, no host APIs — so the same source compiles to a .NET server
host and to a Fable browser host, which is the whole point: one provider mapping, two hosts.

## Using it

```fsharp
open Fuaran.UI.AiWire

// Build a request body. Members serialize in the order written.
let body =
    jobj
        [ "model", jstr "some-model"
          "max_tokens", jint 1024
          "messages", jarr [ jobj [ "role", jstr "user"; "content", jstr "Hello" ] ] ]

let request = HttpRequest.post "/v1/messages" [ "x-api-key", key ] (JsonHost.serialize body)

async {
    let! response = transport.Send request

    if HttpResponse.isSuccess response then
        // Total navigation: every step returns an option, nothing throws.
        let text =
            JsonHost.parse response.Body
            |> Option.bind (JsonValue.tryMember "content")
            |> Option.bind (JsonValue.tryItem 0)
            |> Option.bind (JsonValue.tryMember "text")
            |> Option.bind JsonValue.asString

        return Ok text
    else
        return Error(PermanentClient(response.StatusCode, response.Body))
}
```

The host supplies `transport`. On .NET that is a wrapper over a shared `HttpClient`; in a browser it
is a wrapper over `fetch`. The mapping above does not change between them.

## Reading a number

`JsonValue.Number` carries the token's text, so nothing is lost before you say which width you want.

| Reader | Answers |
|---|---|
| `asInt`, `asInt64` | the integer, exactly, past 2^53 included; `7.0` and `1e3` read as integers, `7.5` does not, nor does any number that is not whole |
| `asDecimal` | the decimal, to its 28 significant digits; a nonzero number below 1e-28 is `None`, never zero |
| `asFloat` | the nearest double, which for a token past a double's range is an infinity |
| `asNumberText` | the token itself |

Each answers `None` for a value it cannot hold. Build a large id with `jint64` and a money amount with
`jdecimal`: `jnum` takes a float and can only write what a float holds.

## Four properties worth knowing

**The parser treats its input as untrusted.** It reads RFC 8259 and nothing looser, and every malformed text is
a refusal value, never an exception: `None` from `JsonHost.parse`, a `JsonRefusal` naming what was expected and
where from `JsonText.tryParse`. Containers nest at most 64 deep and hold at most 1,000,000 entries;
`JsonText.tryParseWith` takes tighter bounds. A lone surrogate written as an escape is refused.

**One text reads the same everywhere.** The parser does not use the browser's `JSON.parse`, which rounds a large
integer, moves a key such as `"10"` ahead of the others and drops all but the last of a duplicated key. Here
members keep the order they arrived in and a duplicate stays visible through `asObject`; `tryMember` answers the
first.

**Object member order is load-bearing.** `JsonValue.Object` carries an ordered array of members, not
a `Map`, and `JsonHost.serialize` emits members in that order. A request body therefore serializes to
the same bytes on .NET and under Fable — which is what makes a cross-host byte-parity claim provable
rather than a matter of two JSON engines happening to agree.

**Nothing here retries, and that is a decision.** `AIProviderError.isRetryable` classifies a failure;
it does not act on one. Whether a rate limit should be retried is the host's call and cannot be made
in a library — in a bring-your-own-key deployment an automatic retry spends the reader's own key, and
the reader is the only party who can weigh that.

## Relationship to the rest of Fuaran

This package has **no dependency on any other `Fuaran.UI.*` package**, and nothing in the Fuaran tree,
renderer or op-stream depends on it. It is a self-contained substrate a host may adopt on its own.

It deliberately does not reuse `Fuaran.Core.Wire.JVal`. That model has no null case — provider bodies
use one — and splits integers from floats where JSON has a single numeric type. The two are not
interchangeable, and substituting one for the other would change round-tripping at the provider
boundary.

## Licence

Apache-2.0. This is a modified copy of the author's own Apache-2.0 wire layer, republished under this
name (Apache-2.0 §4(b): modified copy, 2026-09-12). A fix made here is a fix made to this copy.
