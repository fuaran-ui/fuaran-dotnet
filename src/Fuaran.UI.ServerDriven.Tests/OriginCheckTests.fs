module Fuaran.UI.ServerDriven.Tests.OriginCheckTests

open Expecto
open Fuaran.UI.ServerDriven.OriginCheck

let private req (requestOrigin: string option) (origins: string list) (fetchSites: string list) : OriginRequest =
    { RequestOrigin = requestOrigin
      OriginHeaders = origins
      SecFetchSiteHeaders = fetchSites }

[<Tests>]
let originNormalizationTests =
    testList
        "OriginCheck.tryNormalizeOrigin"
        [ test "canonicalises scheme, host case, and strips default ports" {
              Expect.equal
                  (tryNormalizeOrigin "HTTPS://App.Example.COM:443")
                  (Some "https://app.example.com")
                  "https default port stripped and lowercased"

              Expect.equal
                  (tryNormalizeOrigin "HTTP://LocalHost:80")
                  (Some "http://localhost")
                  "http default port stripped and lowercased"

              Expect.equal
                  (tryNormalizeOrigin "https://app.example.com:8443")
                  (Some "https://app.example.com:8443")
                  "non-default port preserved"

              Expect.equal
                  (tryNormalizeOrigin "https://app.example.com/")
                  (Some "https://app.example.com")
                  "single root trailing slash normalised"

              Expect.equal
                  (tryNormalizeOrigin "http://[::1]:5000")
                  (Some "http://[::1]:5000")
                  "IPv6 literal with non-default port"

              Expect.equal (tryNormalizeOrigin "http://[::1]:80") (Some "http://[::1]") "IPv6 literal default port"
          }

          test "rejects null, wildcards, non-HTTP schemes, userinfo, paths, queries, fragments and bad ports" {
              for bad in
                  [ ""
                    "   "
                    "null"
                    "NULL"
                    "*"
                    "ws://app.example.com"
                    "file:///etc/passwd"
                    "javascript:alert(1)"
                    "app.example.com"
                    "https://user@app.example.com"
                    "https://app.example.com/path"
                    "https://app.example.com//"
                    "https://app.example.com?q=1"
                    "https://app.example.com#frag"
                    "https://app.example.com\\evil"
                    "https://app.example.com:0"
                    "https://app.example.com:65536"
                    "https://app.example.com:"
                    "https://app.example.com:abc"
                    "https://"
                    "https://.example.com"
                    "https://example.com."
                    "https://a..example.com"
                    "https://app.example.com\r\nX-Injected: 1"
                    "https://[::1"
                    "https://::1" ] do
                  Expect.isNone (tryNormalizeOrigin bad) $"'{bad}' must be rejected"
          } ]

[<Tests>]
let originDecisionTests =
    testList
        "OriginCheck.check"
        [ test "default policy allows matching same-origin with or without Sec-Fetch-Site: same-origin" {
              let r1 = req (Some "https://app.example.com") [ "https://app.example.com" ] []

              let r2 =
                  req (Some "https://app.example.com") [ "HTTPS://APP.EXAMPLE.COM:443" ] [ "same-origin" ]

              Expect.equal (check OriginPolicy.defaultPolicy r1) (Ok()) "same-origin with Origin header only"
              Expect.equal (check OriginPolicy.defaultPolicy r2) (Ok()) "same-origin with Origin and Sec-Fetch-Site"
          }

          test "default policy allows missing Origin when Sec-Fetch-Site is same-origin" {
              let r = req (Some "https://app.example.com") [] [ "same-origin" ]
              Expect.equal (check OriginPolicy.defaultPolicy r) (Ok()) "Sec-Fetch-Site: same-origin proves same-origin"
          }

          test "default policy refuses missing Origin and missing Sec-Fetch-Site" {
              let r = req (Some "https://app.example.com") [] []

              Expect.equal
                  (check OriginPolicy.defaultPolicy r)
                  (Error OriginRefusal.MissingOrigin)
                  "no Origin and no Sec-Fetch-Site fails closed"
          }

          test "default policy refuses cross-origin, sibling subdomain, scheme mismatch, and port mismatch" {
              for badOrigin in
                  [ "https://evil.example.com"
                    "https://sub.app.example.com"
                    "http://app.example.com"
                    "https://app.example.com:8443" ] do
                  let r = req (Some "https://app.example.com") [ badOrigin ] [ "cross-site" ]

                  Expect.equal
                      (check OriginPolicy.defaultPolicy r)
                      (Error OriginRefusal.OriginNotAllowed)
                      $"'{badOrigin}' refused"
          }

          test "default policy refuses Origin: null and duplicate Origin headers" {
              let nullReq = req (Some "https://app.example.com") [ "null" ] []

              Expect.equal
                  (check OriginPolicy.defaultPolicy nullReq)
                  (Error OriginRefusal.MalformedOrigin)
                  "Origin: null refused"

              let dupReq =
                  req (Some "https://app.example.com") [ "https://app.example.com"; "https://evil.example.com" ] []

              Expect.equal
                  (check OriginPolicy.defaultPolicy dupReq)
                  (Error OriginRefusal.MalformedOrigin)
                  "duplicate Origin headers refused"
          }

          test "default policy refuses missing RequestOrigin even when Origin is syntactically valid" {
              let r = req None [ "https://app.example.com" ] []

              Expect.equal
                  (check OriginPolicy.defaultPolicy r)
                  (Error OriginRefusal.OriginNotAllowed)
                  "missing RequestOrigin fails closed"
          }

          test "default policy refuses contradictory or non-same-origin Sec-Fetch-Site" {
              for site in [ "cross-site"; "same-site"; "none"; "unknown"; "" ] do
                  let noOrigin = req (Some "https://app.example.com") [] [ site ]

                  Expect.equal
                      (check OriginPolicy.defaultPolicy noOrigin)
                      (Error OriginRefusal.CrossSiteFetchMetadata)
                      $"no Origin + Sec-Fetch-Site: '{site}' refused"

                  let matchingOrigin =
                      req (Some "https://app.example.com") [ "https://app.example.com" ] [ site ]

                  Expect.equal
                      (check OriginPolicy.defaultPolicy matchingOrigin)
                      (Error OriginRefusal.CrossSiteFetchMetadata)
                      $"same Origin contradicted by Sec-Fetch-Site: '{site}' refused"

              let dupSite =
                  req (Some "https://app.example.com") [ "https://app.example.com" ] [ "same-origin"; "cross-site" ]

              Expect.equal
                  (check OriginPolicy.defaultPolicy dupSite)
                  (Error OriginRefusal.CrossSiteFetchMetadata)
                  "duplicate Sec-Fetch-Site refused"
          }

          test "explicit AllowedOrigins allows listed origin even with cross-site Sec-Fetch-Site and refuses unlisted" {
              let policy =
                  { OriginPolicy.defaultPolicy with
                      AllowedOrigins = [ "https://portal.example.com:443"; "https://partner.example.org" ] }

              let listed =
                  req (Some "https://app.example.com") [ "https://portal.example.com" ] [ "cross-site" ]

              Expect.equal (check policy listed) (Ok()) "listed origin passes with cross-site Sec-Fetch-Site"

              let unlisted =
                  req (Some "https://app.example.com") [ "https://other.example.com" ] [ "cross-site" ]

              Expect.equal (check policy unlisted) (Error OriginRefusal.OriginNotAllowed) "unlisted origin refused"

              let missing = req (Some "https://app.example.com") [] []
              Expect.equal (check policy missing) (Error OriginRefusal.MissingOrigin) "missing Origin still refused"

              let sameOriginListedPolicy =
                  { OriginPolicy.defaultPolicy with
                      AllowedOrigins = [ "https://app.example.com" ] }

              let fetchSameOrigin = req (Some "https://app.example.com") [] [ "same-origin" ]

              Expect.equal
                  (check sameOriginListedPolicy fetchSameOrigin)
                  (Ok())
                  "Sec-Fetch-Site: same-origin passes when RequestOrigin is in AllowedOrigins"

              let fetchNotListed = req (Some "https://app.example.com") [] [ "same-origin" ]

              Expect.equal
                  (check policy fetchNotListed)
                  (Error OriginRefusal.OriginNotAllowed)
                  "Sec-Fetch-Site: same-origin refused when RequestOrigin is not in explicit AllowedOrigins"
          }

          test "wildcard or null in AllowedOrigins never opens the policy" {
              let badList =
                  { OriginPolicy.defaultPolicy with
                      AllowedOrigins = [ "*"; "null" ] }

              let r = req (Some "https://app.example.com") [ "https://evil.example.com" ] []
              Expect.equal (check badList r) (Error OriginRefusal.OriginNotAllowed) "wildcard ignored; fails closed"

              let rNull = req (Some "https://app.example.com") [ "null" ] []
              Expect.equal (check badList rNull) (Error OriginRefusal.MalformedOrigin) "null always refused"
          }

          test
              "AllowNonBrowserCallers admits header-less callers while still refusing bad Origin or cross-site Sec-Fetch-Site" {
              let policy =
                  { OriginPolicy.defaultPolicy with
                      AllowNonBrowserCallers = true }

              let headless = req (Some "https://app.example.com") [] []
              Expect.equal (check policy headless) (Ok()) "non-browser caller with no Origin/Sec-Fetch-Site admitted"

              let badOrigin =
                  req (Some "https://app.example.com") [ "https://evil.example.com" ] []

              Expect.equal
                  (check policy badOrigin)
                  (Error OriginRefusal.OriginNotAllowed)
                  "AllowNonBrowserCallers still refuses cross-origin Origin header"

              let crossFetch = req (Some "https://app.example.com") [] [ "cross-site" ]

              Expect.equal
                  (check policy crossFetch)
                  (Error OriginRefusal.CrossSiteFetchMetadata)
                  "AllowNonBrowserCallers still refuses Sec-Fetch-Site: cross-site"
          }

          test "OriginRefusal.describe produces non-empty log-safe text for every case" {
              for r in
                  [ OriginRefusal.MissingOrigin
                    OriginRefusal.MalformedOrigin
                    OriginRefusal.OriginNotAllowed
                    OriginRefusal.CrossSiteFetchMetadata ] do
                  let text = OriginRefusal.describe r
                  Expect.isNonEmpty text $"describe {r} is non-empty"
                  Expect.stringStarts text "origin refused:" $"describe {r} starts consistently"
          } ]
