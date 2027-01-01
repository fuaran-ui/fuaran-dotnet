module Fuaran.UI.ServerDriven.AspNetCore.Tests.InboundTests

// ─── Phase 152 Track D: AspNetCore SSE+POST backend ──────────────
//
// The testable halves of the backend: Inbound.parseLiveEvent (POST body JSON
// → LiveEvent, with the connId stamped from the cookie not the body) and the
// ConnectionRegistry (thread-safe connId → connection routing). The SSE
// streaming handler + POST endpoint are thin ASP.NET glue, browser-verified.

open System
open System.IO
open System.Text
open Expecto
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.OriginCheck
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.AspNetCore
open Fuaran.UI.ServerDriven.AspNetCore.Tests.TestSupport

[<Tests>]
let inboundTests =
    testList
        "Inbound.parseLiveEvent"
        [ test "parses nodeId / event / lastSeq + a typed payload, connId from the cookie" {
              let json =
                  """{"nodeId":"sel","event":"change","payload":{"value":"a","count":3,"on":true},"lastSeq":7}"""

              let ev = Inbound.parseLiveEvent "conn-42" json

              Expect.equal ev.ConnId "conn-42" "connId stamped from the cookie, not the body"
              Expect.equal ev.NodeId "sel" "nodeId"
              Expect.equal ev.Event "change" "event"
              Expect.equal ev.LastSeq 7 "lastSeq"
              Expect.equal (Map.find "value" ev.Payload) (LiveValue.Str "a") "string payload value"
              Expect.equal (Map.find "count" ev.Payload) (LiveValue.Num 3.0) "number payload value"
              Expect.equal (Map.find "on" ev.Payload) (LiveValue.Bool true) "bool payload value"
          }

          test "a missing payload degrades to an empty map (G1 will reject downstream)" {
              let ev = Inbound.parseLiveEvent "c" """{"nodeId":"btn","event":"click"}"""
              Expect.isEmpty ev.Payload "no payload → empty map"
              Expect.equal ev.LastSeq 0 "missing lastSeq → 0"
          }

          test "a null payload value maps to LiveValue.Null" {
              let ev =
                  Inbound.parseLiveEvent "c" """{"nodeId":"sel","event":"change","payload":{"value":null}}"""

              Expect.equal (Map.find "value" ev.Payload) LiveValue.Null "null → LiveValue.Null"
          }

          test "junk fields degrade to safe empties (never throws past JSON parse)" {
              let ev = Inbound.parseLiveEvent "c" """{"unexpected":123}"""
              Expect.equal ev.NodeId "" "no nodeId → empty (G1 rejects)"
              Expect.equal ev.Event "" "no event → empty"
          }

          test "an out-of-Int32-range lastSeq degrades to 0, never overflows (Phase 211 M1)" {
              let ev =
                  Inbound.parseLiveEvent "c" """{"nodeId":"btn","event":"click","lastSeq":9999999999999}"""

              Expect.equal ev.LastSeq 0 "out-of-range lastSeq → 0 (no OverflowException)"
          } ]

// Phase 211 (C2/M1): the guarded parse both transports share — a malformed body
// is None (→ a clean 400 / WS skip), never an unhandled exception.
[<Tests>]
let guardedParseTests =
    testList
        "Inbound.tryParseLiveEvent (guarded, Phase 211)"
        [ test "a well-formed body parses to Some, connId stamped" {
              match Inbound.tryParseLiveEvent "conn-9" """{"nodeId":"btn","event":"click"}""" with
              | Some ev ->
                  Expect.equal ev.ConnId "conn-9" "connId stamped"
                  Expect.equal ev.NodeId "btn" "nodeId parsed"
              | None -> failtest "expected Some for a well-formed body"
          }

          test "a non-JSON body is None (default-deny → 400), never throws" {
              Expect.isNone (Inbound.tryParseLiveEvent "c" "not json at all {") "malformed → None"
          }

          test "an empty body is None, never throws" { Expect.isNone (Inbound.tryParseLiveEvent "c" "") "empty → None" }

          test "a structurally-valid-but-junk body is Some safe-empties (G1 rejects, not a parse failure)" {
              match Inbound.tryParseLiveEvent "c" """{"unexpected":123}""" with
              | Some ev ->
                  Expect.equal ev.NodeId "" "no nodeId → empty"
                  Expect.equal ev.Event "" "no event → empty"
              | None -> failtest "junk-but-valid JSON is not malformed — expected Some"
          }

          test "an out-of-range lastSeq still parses to Some with lastSeq 0 (M1)" {
              match Inbound.tryParseLiveEvent "c" """{"nodeId":"n","event":"click","lastSeq":9999999999999}""" with
              | Some ev -> Expect.equal ev.LastSeq 0 "out-of-range → 0, still Some"
              | None -> failtest "out-of-range lastSeq is not a parse failure — expected Some"
          }

          test "Phase 3036 — 1e500 numeric payload degrades safely without throwing or producing non-finite float" {
              let json =
                  """{"nodeId":"n","event":"change","payload":{"x":1e500,"y":-1e500,"ok":42.5}}"""

              match Inbound.tryParseLiveEvent "c" json with
              | Some ev ->
                  Expect.equal (Map.find "x" ev.Payload) LiveValue.Null "1e500 degrades to LiveValue.Null"
                  Expect.equal (Map.find "y" ev.Payload) LiveValue.Null "-1e500 degrades to LiveValue.Null"
                  Expect.equal (Map.find "ok" ev.Payload) (LiveValue.Num 42.5) "finite numbers still parse"
              | None -> failtest "overflowing numeric payload must not crash or drop valid JSON envelope"
          } ]

// A trivial ILiveConnection stub recording the events routed to it.
type private StubConn(sink: ResizeArray<LiveEvent>) =
    interface ILiveConnection with
        member _.Handle ev = sink.Add ev
        member _.Resync _ = ()
        member _.Channel = SseChannel()

[<Tests>]
let registryTests =
    testList
        "ConnectionRegistry"
        [ test "routes an event to the registered connection by id" {
              let sink = ResizeArray<LiveEvent>()
              let registry = ConnectionRegistry()
              registry.Add("c1", StubConn(sink))

              let ev =
                  { ConnId = "c1"
                    NodeId = "n"
                    Event = "click"
                    Payload = Map.empty
                    LastSeq = 0 }

              match registry.TryGet "c1" with
              | Some conn -> conn.Handle ev
              | None -> failtest "expected a registered connection"

              Expect.equal (List.ofSeq sink) [ ev ] "the event reached the right connection"
          }

          test "an unknown connId resolves to None (event dropped, default-deny)" {
              let registry = ConnectionRegistry()
              Expect.isNone (registry.TryGet "ghost") "no connection for an unknown id"
          }

          test "Remove deregisters and decrements the count" {
              let registry = ConnectionRegistry()
              registry.Add("c1", StubConn(ResizeArray()))
              registry.Add("c2", StubConn(ResizeArray()))
              Expect.equal registry.Count 2 "two live connections"
              registry.Remove "c1"
              Expect.equal registry.Count 1 "one after removal"
              Expect.isNone (registry.TryGet "c1") "removed connection is gone"
          } ]

let private postEventWithOrigin
    (configure: Endpoints.LiveAppConfig<int, int> -> Endpoints.LiveAppConfig<int, int>)
    (scheme: string)
    (host: string)
    (origin: string option)
    (secFetchSite: string option)
    =
    task {
        let rejections = ResizeArray<OriginRefusal>()

        let baseConfig =
            { Endpoints.defaultConfig (fun () ->
                  Driver.init
                      (DriverServices.create (fun _ -> ""))
                      (fun (_: int) (m: int) -> m)
                      (fun (_: int) -> Fuaran.UI.Fuaran.markdown "n" "")
                      0) with
                OnOriginRejected = fun reason -> rejections.Add reason }

        let config = configure baseConfig
        let app = WebApplication.CreateBuilder().Build()
        let registry = Endpoints.mapFuaranLive app config
        let sink = ResizeArray<LiveEvent>()
        registry.Add("c1", StubConn(sink))
        let token = ConnToken.sign config.Secret "" "c1"

        let ctx = DefaultHttpContext()
        ctx.RequestServices <- app.Services
        ctx.Request.Method <- "POST"
        ctx.Request.Scheme <- scheme

        if not (String.IsNullOrEmpty host) then
            ctx.Request.Host <- HostString host

        origin |> Option.iter (fun o -> ctx.Request.Headers["Origin"] <- o)

        secFetchSite
        |> Option.iter (fun s -> ctx.Request.Headers["Sec-Fetch-Site"] <- s)

        ctx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString token}"
        ctx.Request.Body <- new MemoryStream(Encoding.UTF8.GetBytes """{"nodeId":"n","event":"click"}""")

        let! answered = within ((delegateAt app config.EventPath).Invoke ctx)
        Expect.isTrue answered "the POST answers"
        return ctx.Response.StatusCode, sink.Count, List.ofSeq rejections
    }

[<Tests>]
let originCheckTests =
    testList
        "Phase 3356 — SSE event POST origin check"
        [ testTask "cross-origin event POST is refused 403, reaches hook, and never reaches the connection" {
              let! status, delivered, rejections =
                  postEventWithOrigin id "https" "app.example.com" (Some "https://evil.example.com") (Some "cross-site")

              Expect.equal status 403 "cross-origin event POST must be refused 403"
              Expect.equal delivered 0 "cross-origin event must never reach the connection"
              Expect.equal rejections [ OriginRefusal.OriginNotAllowed ] "rejection hook receives OriginNotAllowed"
          }

          testTask "event POST with no Origin and no Sec-Fetch-Site is refused 403 by default" {
              let! status, delivered, rejections = postEventWithOrigin id "https" "app.example.com" None None

              Expect.equal status 403 "no-Origin POST must be refused 403 by default"
              Expect.equal delivered 0 "no-Origin event must never reach the connection"
              Expect.equal rejections [ OriginRefusal.MissingOrigin ] "rejection hook receives MissingOrigin"
          }

          testTask "Origin: null and Sec-Fetch-Site: cross-site are refused 403 with distinct reasons" {
              let! statusNull, deliveredNull, rejectionsNull =
                  postEventWithOrigin id "https" "app.example.com" (Some "null") None

              Expect.equal statusNull 403 "Origin: null refused 403"
              Expect.equal deliveredNull 0 "Origin: null never reaches connection"
              Expect.equal rejectionsNull [ OriginRefusal.MalformedOrigin ] "hook receives MalformedOrigin"

              let! statusFetch, deliveredFetch, rejectionsFetch =
                  postEventWithOrigin id "https" "app.example.com" None (Some "cross-site")

              Expect.equal statusFetch 403 "Sec-Fetch-Site: cross-site refused 403"
              Expect.equal deliveredFetch 0 "cross-site fetch never reaches connection"

              Expect.equal
                  rejectionsFetch
                  [ OriginRefusal.CrossSiteFetchMetadata ]
                  "hook receives CrossSiteFetchMetadata"
          }

          testTask "same-origin event POST passes 204 and reaches the connection" {
              let! status, delivered, rejections =
                  postEventWithOrigin id "https" "app.example.com" (Some "https://app.example.com") (Some "same-origin")

              Expect.equal status 204 "same-origin POST is accepted"
              Expect.equal delivered 1 "event reaches the connection"
              Expect.isEmpty rejections "hook is not called on an allowed request"
          }

          testTask "listed AllowedOrigins admits configured origin and refuses unlisted" {
              let withList (c: Endpoints.LiveAppConfig<int, int>) =
                  { c with
                      AllowedOrigins = [ "https://portal.example.com" ] }

              let! okStatus, okDelivered, okRejections =
                  postEventWithOrigin
                      withList
                      "https"
                      "app.example.com"
                      (Some "https://portal.example.com")
                      (Some "cross-site")

              Expect.equal okStatus 204 "listed origin passes even with Sec-Fetch-Site: cross-site"
              Expect.equal okDelivered 1 "event reaches the connection"
              Expect.isEmpty okRejections "hook is not called"

              let! badStatus, badDelivered, badRejections =
                  postEventWithOrigin
                      withList
                      "https"
                      "app.example.com"
                      (Some "https://other.example.com")
                      (Some "cross-site")

              Expect.equal badStatus 403 "unlisted origin is refused 403"
              Expect.equal badDelivered 0 "unlisted event never reaches connection"
              Expect.equal badRejections [ OriginRefusal.OriginNotAllowed ] "hook receives OriginNotAllowed"
          }

          testTask "AllowNonBrowserCallers admits header-less POST while still refusing cross-origin" {
              let withNonBrowser (c: Endpoints.LiveAppConfig<int, int>) =
                  { c with AllowNonBrowserCallers = true }

              let! okStatus, okDelivered, okRejections =
                  postEventWithOrigin withNonBrowser "https" "app.example.com" None None

              Expect.equal okStatus 204 "non-browser caller with no Origin passes when opted in"
              Expect.equal okDelivered 1 "event reaches connection"
              Expect.isEmpty okRejections "hook is not called"

              let! badStatus, badDelivered, badRejections =
                  postEventWithOrigin
                      withNonBrowser
                      "https"
                      "app.example.com"
                      (Some "https://evil.example.com")
                      (Some "cross-site")

              Expect.equal badStatus 403 "cross-origin POST is still refused even when AllowNonBrowserCallers is true"
              Expect.equal badDelivered 0 "cross-origin event never reaches connection"
              Expect.equal badRejections [ OriginRefusal.OriginNotAllowed ] "hook receives OriginNotAllowed"
          } ]
