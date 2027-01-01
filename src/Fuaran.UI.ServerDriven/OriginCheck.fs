module Fuaran.UI.ServerDriven.OriginCheck

open System

// ============================================================================
//  Shared origin check for the live transports (Phase 3356).
//
//  One pure, ASP.NET-free, Fable-clean decision function over the request's
//  `Origin` header, `Sec-Fetch-Site` header, the request's own origin, and
//  the host's `OriginPolicy`. Both the SSE event POST endpoint and the
//  WebSocket endpoints call this function so the two transports cannot
//  diverge on who may reach a live session.
//
//  Default policy (`OriginPolicy.defaultPolicy`):
//    - `AllowedOrigins = []`: only the request's own origin is allowed.
//    - `AllowNonBrowserCallers = false`: a request that proves no origin
//      (neither a valid `Origin` nor `Sec-Fetch-Site: same-origin`) is
//      refused.
//
//  Log safety: `OriginRefusal` carries no raw client header strings, so
//  `OriginRefusal.describe` is safe to pass directly to an always-on host
//  logger without risking log injection or leaking untrusted header bytes.
// ============================================================================

/// Why the origin check refused an incoming transport request.
[<RequireQualifiedAccess>]
type OriginRefusal =
    /// Neither `Origin` nor `Sec-Fetch-Site: same-origin` was presented, and
    /// non-browser callers are not enabled.
    | MissingOrigin
    /// The `Origin` header was `"null"`, empty, syntactically invalid, or
    /// repeated on the request.
    | MalformedOrigin
    /// The presented origin did not match the request's own origin (when no
    /// origins are listed) or any configured entry in `AllowedOrigins`.
    | OriginNotAllowed
    /// `Sec-Fetch-Site` was malformed, repeated, or reported a non-same-origin
    /// fetch (`cross-site`, `same-site`, or `none`) without an explicitly
    /// allowed `Origin`.
    | CrossSiteFetchMetadata

module OriginRefusal =
    /// A short, log-safe description of an origin refusal (carries no raw
    /// client header values).
    let describe (reason: OriginRefusal) : string =
        match reason with
        | OriginRefusal.MissingOrigin ->
            "origin refused: request presented no Origin or same-origin Sec-Fetch-Site header"
        | OriginRefusal.MalformedOrigin ->
            "origin refused: Origin header is missing a valid scheme/host, is 'null', or is repeated"
        | OriginRefusal.OriginNotAllowed ->
            "origin refused: Origin is not same-origin and is not in the configured AllowedOrigins"
        | OriginRefusal.CrossSiteFetchMetadata ->
            "origin refused: Sec-Fetch-Site indicates a non-same-origin fetch or is malformed"

/// Host-configured origin policy shared by both live transports.
type OriginPolicy =
    {
        /// Explicit origin allowlist (`scheme://host[:port]`). When empty
        /// (default), only the request's own origin is allowed. When non-empty,
        /// the request must prove an origin listed here. Entries that fail
        /// canonicalisation (such as `"*"` or `"null"`) are ignored so the
        /// policy fails closed.
        AllowedOrigins: string list
        /// Whether callers that are not browsers (requests sending neither
        /// `Origin` nor `Sec-Fetch-Site`) are permitted. Defaults to `false`
        /// (fail closed). Set to `true` only when the host deliberately serves
        /// non-browser clients (CLIs, services, native apps) authenticated
        /// independently of ambient browser cookies. Even when `true`, a request
        /// that DOES send an `Origin` or `Sec-Fetch-Site` header is still
        /// checked against the policy.
        AllowNonBrowserCallers: bool
    }

module OriginPolicy =
    /// The fail-closed default: same-origin only, refusing requests that prove
    /// no origin.
    let defaultPolicy: OriginPolicy =
        { AllowedOrigins = []
          AllowNonBrowserCallers = false }

/// The origin signals extracted from an incoming HTTP request.
type OriginRequest =
    {
        /// The request's own origin (`scheme://host[:port]`), derived from the
        /// request's `Scheme` and `Host`, or `None` when absent.
        RequestOrigin: string option
        /// The raw `Origin` header value(s) on the request (empty when absent;
        /// length > 1 when repeated).
        OriginHeaders: string list
        /// The raw `Sec-Fetch-Site` header value(s) on the request (empty when
        /// absent; length > 1 when repeated).
        SecFetchSiteHeaders: string list
    }

[<RequireQualifiedAccess>]
type private FetchSite =
    | SameOrigin
    | SameSite
    | CrossSite
    | None

let private isAsciiDigit (c: char) = c >= '0' && c <= '9'

let private isAsciiHex (c: char) =
    (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')

let private isHostnameChar (c: char) =
    (c >= 'a' && c <= 'z')
    || (c >= 'A' && c <= 'Z')
    || (c >= '0' && c <= '9')
    || c = '-'
    || c = '.'

let private hasForbiddenControlOrSpace (s: string) =
    let mutable found = false
    let mutable i = 0

    while not found && i < s.Length do
        let code = int s.[i]

        if code <= 0x20 || code = 0x7F then
            found <- true

        i <- i + 1

    found

let private tryParsePort (s: string) : int option =
    if s.Length < 1 || s.Length > 5 then
        None
    else
        let mutable value = 0
        let mutable valid = true
        let mutable i = 0

        while valid && i < s.Length do
            let c = s.[i]

            if isAsciiDigit c then
                value <- value * 10 + (int c - int '0')
            else
                valid <- false

            i <- i + 1

        if valid && value >= 1 && value <= 65535 then
            Some value
        else
            None

let private isValidIpv6Inner (inner: string) =
    if inner.Length = 0 then
        false
    else
        let mutable hasColon = false
        let mutable valid = true
        let mutable i = 0

        while valid && i < inner.Length do
            let c = inner.[i]

            if c = ':' then
                hasColon <- true
            elif not (isAsciiHex c || c = '.') then
                valid <- false

            i <- i + 1

        valid && hasColon

let private isValidHostname (host: string) =
    if host.Length = 0 || host.[0] = '.' || host.[host.Length - 1] = '.' then
        false
    else
        let mutable valid = true
        let mutable prevDot = false
        let mutable i = 0

        while valid && i < host.Length do
            let c = host.[i]

            if not (isHostnameChar c) then
                valid <- false
            elif c = '.' then
                if prevDot then
                    valid <- false

                prevDot <- true
            else
                prevDot <- false

            i <- i + 1

        valid

/// Canonicalise an HTTP(S) origin string to `scheme://host[:nonDefaultPort]`.
/// Rejects `"null"`, empty/blank strings, non-HTTP(S) schemes, userinfo,
/// non-root paths, queries, fragments, control/whitespace characters, invalid
/// hosts and out-of-range ports. Pure string parsing with no `System.Uri`
/// dependency so .NET and Fable behave identically.
let tryNormalizeOrigin (raw: string) : string option =
    if String.IsNullOrWhiteSpace raw then
        None
    else
        let trimmed = raw.Trim()

        if hasForbiddenControlOrSpace trimmed then
            None
        else
            let parsedScheme =
                if trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) then
                    Some("https", 443, trimmed.Substring 8)
                elif trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) then
                    Some("http", 80, trimmed.Substring 7)
                else
                    None

            match parsedScheme with
            | None -> None
            | Some(scheme, defaultPort, rest) ->
                // Allow at most a single trailing slash (as an absolute root
                // URI carries), while refusing any path segment, query,
                // fragment, userinfo or backslash.
                let authority =
                    if rest.EndsWith("/", StringComparison.Ordinal) then
                        rest.Substring(0, rest.Length - 1)
                    else
                        rest

                if
                    authority.Length = 0
                    || authority.IndexOf('/') >= 0
                    || authority.IndexOf('?') >= 0
                    || authority.IndexOf('#') >= 0
                    || authority.IndexOf('@') >= 0
                    || authority.IndexOf('\\') >= 0
                then
                    None
                else
                    let parsedAuthority =
                        if authority.[0] = '[' then
                            let closeIdx = authority.IndexOf(']')

                            if closeIdx <= 1 then
                                None
                            else
                                let inner = authority.Substring(1, closeIdx - 1)

                                if not (isValidIpv6Inner inner) then
                                    None
                                else
                                    let host = "[" + inner.ToLowerInvariant() + "]"
                                    let tail = authority.Substring(closeIdx + 1)

                                    if tail.Length = 0 then
                                        Some(host, None)
                                    elif tail.[0] = ':' then
                                        tryParsePort (tail.Substring 1) |> Option.map (fun p -> host, Some p)
                                    else
                                        None
                        elif authority.IndexOf('[') >= 0 || authority.IndexOf(']') >= 0 then
                            None
                        else
                            let colonIdx = authority.IndexOf(':')

                            if colonIdx < 0 then
                                if isValidHostname authority then
                                    Some(authority.ToLowerInvariant(), None)
                                else
                                    None
                            elif authority.IndexOf(':', colonIdx + 1) >= 0 then
                                None
                            else
                                let hostRaw = authority.Substring(0, colonIdx)
                                let portRaw = authority.Substring(colonIdx + 1)

                                if isValidHostname hostRaw then
                                    tryParsePort portRaw |> Option.map (fun p -> hostRaw.ToLowerInvariant(), Some p)
                                else
                                    None

                    match parsedAuthority with
                    | None -> None
                    | Some(host, None) -> Some(sprintf "%s://%s" scheme host)
                    | Some(host, Some p) when p = defaultPort -> Some(sprintf "%s://%s" scheme host)
                    | Some(host, Some p) -> Some(sprintf "%s://%s:%d" scheme host p)

let private parseFetchSite (headers: string list) : Result<FetchSite option, OriginRefusal> =
    match headers with
    | [] -> Ok None
    | [ raw ] ->
        if String.IsNullOrWhiteSpace raw then
            Error OriginRefusal.CrossSiteFetchMetadata
        else
            match raw.Trim().ToLowerInvariant() with
            | "same-origin" -> Ok(Some FetchSite.SameOrigin)
            | "same-site" -> Ok(Some FetchSite.SameSite)
            | "cross-site" -> Ok(Some FetchSite.CrossSite)
            | "none" -> Ok(Some FetchSite.None)
            | _ -> Error OriginRefusal.CrossSiteFetchMetadata
    | _ -> Error OriginRefusal.CrossSiteFetchMetadata

/// Decide whether `request` is allowed under `policy`.
///
/// Rules:
///   1. Repeated `Origin` headers are refused (`MalformedOrigin`); repeated or
///      unrecognised `Sec-Fetch-Site` headers are refused
///      (`CrossSiteFetchMetadata`).
///   2. When an `Origin` header is present, it must canonicalise to an HTTP(S)
///      origin (`"null"` and malformed values are refused as `MalformedOrigin`).
///      - With `AllowedOrigins = []`, it must equal the canonical
///        `RequestOrigin`, and `Sec-Fetch-Site` (if present) must be
///        `same-origin`.
///      - With a non-empty `AllowedOrigins`, it must be in the canonicalised
///        allowlist (cross-site or same-site `Sec-Fetch-Site` is expected for
///        explicitly listed origins).
///   3. When `Origin` is absent:
///      - `Sec-Fetch-Site: same-origin` proves same-origin (admitted when
///        `AllowedOrigins = []`, or when `RequestOrigin` is in
///        `AllowedOrigins`).
///      - Any other `Sec-Fetch-Site` (`cross-site`, `same-site`, `none`) is
///        refused (`CrossSiteFetchMetadata`), even when
///        `AllowNonBrowserCallers = true`.
///      - When neither `Origin` nor `Sec-Fetch-Site` is present, the request is
///        admitted only if `AllowNonBrowserCallers = true`; otherwise it is
///        refused (`MissingOrigin`).
let check (policy: OriginPolicy) (request: OriginRequest) : Result<unit, OriginRefusal> =
    if request.OriginHeaders.Length > 1 then
        Error OriginRefusal.MalformedOrigin
    else
        match parseFetchSite request.SecFetchSiteHeaders with
        | Error refusal -> Error refusal
        | Ok fetchSite ->
            match request.OriginHeaders with
            | [ rawOrigin ] ->
                match tryNormalizeOrigin rawOrigin with
                | None -> Error OriginRefusal.MalformedOrigin
                | Some origin ->
                    match policy.AllowedOrigins with
                    | [] ->
                        match request.RequestOrigin |> Option.bind tryNormalizeOrigin with
                        | Some expected when String.Equals(origin, expected, StringComparison.Ordinal) ->
                            match fetchSite with
                            | None
                            | Some FetchSite.SameOrigin -> Ok()
                            | Some _ -> Error OriginRefusal.CrossSiteFetchMetadata
                        | _ -> Error OriginRefusal.OriginNotAllowed
                    | configured ->
                        let allowSet = configured |> List.choose tryNormalizeOrigin |> Set.ofList

                        if allowSet.Contains origin then
                            Ok()
                        else
                            Error OriginRefusal.OriginNotAllowed
            | [] ->
                match fetchSite with
                | Some FetchSite.SameOrigin ->
                    match policy.AllowedOrigins with
                    | [] -> Ok()
                    | configured ->
                        let allowSet = configured |> List.choose tryNormalizeOrigin |> Set.ofList

                        match request.RequestOrigin |> Option.bind tryNormalizeOrigin with
                        | Some reqOrigin when allowSet.Contains reqOrigin -> Ok()
                        | _ -> Error OriginRefusal.OriginNotAllowed
                | Some _ -> Error OriginRefusal.CrossSiteFetchMetadata
                | None ->
                    if policy.AllowNonBrowserCallers then
                        Ok()
                    else
                        Error OriginRefusal.MissingOrigin
            | _ -> Error OriginRefusal.MalformedOrigin
