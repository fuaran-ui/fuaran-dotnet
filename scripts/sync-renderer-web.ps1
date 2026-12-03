#Requires -Version 7.0
<#
.SYNOPSIS
    Sync (or drift-guard) the embedded browser-renderer assets in
    src/Fuaran.UI.Renderer.Web/content/.

.DESCRIPTION
    `Fuaran.UI.Renderer.Web` embeds a BUILT ARTEFACT from another repository —
    the `@fuaran-ui/renderer` standalone browser bundle — so that a .NET
    consumer needs no Node toolchain. This script is the only sanctioned way
    that copy is made, and the reference-CSS discipline generalised: the copy is
    GENERATED, never hand-placed, and a check target fails when it is stale.

    The claim the package makes is precise and worth restating, because it is
    easy to overstate: **maintainers run Node to produce the bundle; consumers
    never do.** The bundle and its fingerprint are COMMITTED, so this repo — and
    a single-repo CI checkout, and a consumer's restore — build with no Node
    present at all.

    WHAT IS SYNCED

      content/fuaran-renderer.js      a byte copy of the fuaran-ts standalone
                                     bundle
      content/fuaran-renderer.json    the fingerprint sidecar: which package and
                                     version the bundle came from, the bundle's
                                     own BUNDLE_VERSION / WIRE_PROFILE stamps,
                                     the reference stylesheet's class-vocabulary
                                     fingerprint at sync time, and a SHA-256 of
                                     the copied bytes
      content/fuaran-renderer.package.json
                                     a byte copy of the renderer package's own
                                     package.json at sync time (Phase 2445). NOT
                                     embedded in the package: it is the record
                                     the workspace's declared-copies sweep
                                     (`copies.json`) compares with the sibling's
                                     tracked manifest, so a version move in
                                     fuaran-ts is named against the fuaran-ts
                                     file that moved, before any gate here runs

    The reference STYLESHEET is deliberately not synced here: the package embeds
    the canonical file where it lies (a `<EmbeddedResource>` link), so there is
    no copy of it in this package to drift.

    WHAT THE CHECK CAN AND CANNOT SEE

    Two questions, and only one is answerable offline:

      * Does the recorded package MANIFEST still match the sibling's
        package.json byte for byte (and, as its most common reason not to, the
        recorded renderer VERSION), and does the recorded vocabulary fingerprint
        still match `Theme.vocabularyFingerprint`? Answerable from committed
        text, always, and this is what runs in the `Check` gate. The manifest
        comparison is the same question `copies.json` asks on the workspace sweep,
        so the gate and the sweep cannot disagree.

      * Do the embedded BYTES still match a freshly built bundle? Answerable
        only where the bundle has been built — it is a gitignored build output
        in fuaran-ts. Checked when present, reported as NOT CHECKED when not,
        and reported as NOT CHECKED when present but STALE: a build output older
        than the sources it claims to come from answers for a tree that no
        longer exists, and comparing against it measures the age of a file
        rather than the agreement of two sources.

    A version-level match with unbuilt bytes is therefore a weaker statement
    than a byte match, and the check says which it made rather than printing one
    word for both.

.PARAMETER Check
    Report drift and exit non-zero; write nothing. The default when neither
    switch is given.

.PARAMETER Sync
    Copy the bundle and rewrite the fingerprint.

.PARAMETER SkipBuild
    With -Sync, use the bundle already in fuaran-ts rather than rebuilding it.
    Useful when the workspace build has just run.
#>
[CmdletBinding()]
param(
    [switch] $Check,
    [switch] $Sync,
    [switch] $SkipBuild,
    # Phase 1648 - the WRITER's own escaping, exercised.
    #
    # Phase 1532 fixed the sidecar READER's escapes and pinned them with an F#
    # round-trip test, and added `ConvertTo-JsonStringValue` below so this writer
    # agreed. Nothing tested the writer: the F# round trip starts from the F#
    # writer, so it can only ever prove one of the two halves. That is the same
    # asymmetry the whole two-writers-of-one-format hazard is about, arriving in
    # the test suite rather than in the data.
    #
    # Runs offline, needs no fuaran-ts, touches no file, and takes milliseconds -
    # so the gate runs it unconditionally rather than only where a sync is
    # possible.
    [switch] $SelfTest
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

# Phase 1690 - FUARAN_TS_ROOT overrides the sibling walk, on the contract the
# corpus and the stylesheet already have (FUARAN_WIRE_FIXTURES, Phase 1647;
# FUARAN_CSS_SIBLINGS, Phase 1647). Without it this script resolves the sibling
# by a `..` hop, so a session working in its own worktree either BUILDS INTO a
# checkout it does not own, or - with -Check - measures its own embedded copy
# against whatever that checkout happens to have on disk.
#
# Both halves bit on the day this was added. The other checkout's standalone
# bundle is a GITIGNORED BUILD OUTPUT, so it can be days old and built from
# sources that have since moved: a five-day-old artefact there reported drift
# against an embedded copy that a fresh build of the SAME sources reproduced
# byte for byte. The check was measuring the age of a file rather than the
# agreement of two sources, and a session cannot fix that without writing into a
# tree that is not its own.
#
# A malformed value is REFUSED rather than ignored, per the FUARAN_CSS_SIBLINGS
# precedent: falling back to the default would write into, or measure, the very
# checkout the override was set to leave alone.
$tsRepo =
    if ($env:FUARAN_TS_ROOT) {
        $declared = $env:FUARAN_TS_ROOT.Trim()

        if (-not (Test-Path -LiteralPath $declared -PathType Container)) {
            throw "FUARAN_TS_ROOT names '$declared', which is not a directory. Refusing to fall back to the sibling walk: the fallback would reach the checkout the override exists to leave alone."
        }

        (Resolve-Path -LiteralPath $declared).Path
    }
    else {
        Join-Path (Split-Path $repoRoot -Parent) "fuaran-ts"
    }
$rendererPkg = Join-Path $tsRepo "packages/renderer"
$builtBundle = Join-Path $rendererPkg "standalone/fuaran-renderer.global.js"
$standaloneSrc = Join-Path $rendererPkg "src/standalone.tsx"
$tsPackageJson = Join-Path $rendererPkg "package.json"

$contentDir = Join-Path $repoRoot "src/Fuaran.UI.Renderer.Web/content"
$embeddedBundle = Join-Path $contentDir "fuaran-renderer.js"
$embeddedFingerprint = Join-Path $contentDir "fuaran-renderer.json"
$embeddedManifest = Join-Path $contentDir "fuaran-renderer.package.json"
$themeSource = Join-Path $repoRoot "src/Fuaran.UI.Renderer.Core/Theme.fs"

function Invoke-Pnpm {
    # Node ships a pnpm.ps1 shim that rebuilds args from the caller's
    # command-line text via Substring(InvocationName.Length). Called from inside
    # another .ps1 as `& pnpm build`, the slice eats the leading characters and
    # pnpm sees a mangled command. Resolving pnpm.cmd directly skips the shim.
    #
    # `Get-Command pnpm.cmd` returns EVERY pnpm.cmd on PATH - pin to the first
    # match, or `$cmd.Source` is an array and `& $cmd.Source` concatenates the
    # paths into one bogus string.
    [CmdletBinding()]
    param([Parameter(ValueFromRemainingArguments = $true)] $Arguments)
    $cmd = Get-Command pnpm.cmd -CommandType Application -ErrorAction Stop | Select-Object -First 1
    & $cmd.Source @Arguments
}

function Get-Sha256([string] $path) {
    (Get-FileHash -Path $path -Algorithm SHA256).Hash
}

# Phase 1690 - the second half of the same finding the FUARAN_TS_ROOT note above
# records, and the half that override could not reach.
#
# The byte comparison below reads a GITIGNORED BUILD OUTPUT in another checkout.
# Nothing rebuilds it, so it is whatever that checkout last happened to produce -
# and where the sources have since moved, it describes a tree that no longer
# exists. Compared against a correctly-synced embedded copy it reports DRIFT, in
# the direction that invites the repair which would actually BREAK the repo: a
# `-Sync` from a stale artefact overwrites a current bundle with an old one, and
# the gate then goes green on the regression.
#
# Measured the day this shipped: the sibling's artefact was five days old, six
# renderer commits behind its own sources, and the embedded copy it called stale
# was byte-identical to a fresh build of those same sources.
#
# So the artefact's own age decides whether it may answer at all. Older than the
# sources it comes from => NOT CHECKED with the reason, never a drift claim; the
# strong check keeps running wherever the artefact is genuinely current, which is
# the ordinary build-then-check flow. It can only ever WITHDRAW a byte
# comparison, never assert one, so a real drift on a fresh artefact still fails.
function Get-NewestWriteTimeUtc([string[]] $paths) {
    $newest = [datetime]::MinValue

    foreach ($path in $paths) {
        if (-not (Test-Path -LiteralPath $path)) { continue }

        $item = Get-Item -LiteralPath $path -Force

        if ($item.PSIsContainer) {
            foreach ($file in Get-ChildItem -LiteralPath $path -Recurse -File -Force) {
                if ($file.LastWriteTimeUtc -gt $newest) { $newest = $file.LastWriteTimeUtc }
            }
        }
        elseif ($item.LastWriteTimeUtc -gt $newest) {
            $newest = $item.LastWriteTimeUtc
        }
    }

    $newest
}

# A build output is STALE when the sources it is built from have been written
# since. Unreadable sources (nothing found) answer FALSE rather than TRUE: this
# guard withdraws a check, and a guard that fires on a question it cannot answer
# would withdraw every check on a checkout it merely failed to read.
function Test-BuiltBundleStale([string] $bundlePath, [string[]] $sourcePaths) {
    if (-not (Test-Path -LiteralPath $bundlePath)) { return $false }

    $newestSource = Get-NewestWriteTimeUtc $sourcePaths
    if ($newestSource -eq [datetime]::MinValue) { return $false }

    $newestSource -gt (Get-Item -LiteralPath $bundlePath -Force).LastWriteTimeUtc
}

# The standalone bundle inlines everything it imports, so it is built from the
# renderer package AND every workspace package the renderer depends on, directly
# or through another. Checking only the renderer's own sources let a bundle
# built before a change to one of those (an ops-package merge, say) pass as
# current and report drift against an embedded copy a rebuild reproduced byte
# for byte.
#
# The set is DERIVED from the manifests rather than listed: the closure over
# `dependencies`, `peerDependencies` and `optionalDependencies` whose spec is a
# `workspace:` one. `devDependencies` are not followed - they serve the
# package's tests and are not part of what the bundle imports. A workspace name
# this cannot resolve contributes nothing, on the same withdraw-only principle
# as Test-BuiltBundleStale: an unreadable source never withdraws a check.
function Get-BundleSourcePaths([string] $tsRoot, [string] $packageDir) {
    $byName = @{}

    foreach ($manifest in Get-ChildItem -Path (Join-Path $tsRoot "*/*/package.json") -File -Force -ErrorAction SilentlyContinue) {
        if ($manifest.FullName -match '[\\/]node_modules[\\/]') { continue }

        try { $json = Get-Content -Raw -LiteralPath $manifest.FullName | ConvertFrom-Json -AsHashtable }
        catch { continue }

        if ($json -and $json["name"] -and -not $byName.ContainsKey($json["name"])) {
            $byName[$json["name"]] = $manifest.DirectoryName
        }
    }

    $visited = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $queue = [System.Collections.Generic.Queue[string]]::new()
    $queue.Enqueue((Resolve-Path -LiteralPath $packageDir).Path)
    $paths = @()

    while ($queue.Count -gt 0) {
        $dir = $queue.Dequeue()
        if (-not $visited.Add($dir)) { continue }

        $manifestPath = Join-Path $dir "package.json"
        $paths += @((Join-Path $dir "src"), $manifestPath)

        if (-not (Test-Path -LiteralPath $manifestPath)) { continue }

        try { $json = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json -AsHashtable }
        catch { continue }

        foreach ($section in "dependencies", "peerDependencies", "optionalDependencies") {
            $deps = $json[$section]
            if (-not $deps) { continue }

            foreach ($name in $deps.Keys) {
                if ("$($deps[$name])".StartsWith("workspace:") -and $byName.ContainsKey($name)) {
                    $queue.Enqueue($byName[$name])
                }
            }
        }
    }

    $paths
}

# Read a single-quoted string constant out of a TypeScript source file. The
# stamps are `export const BUNDLE_VERSION = '0.1.0';` - a regex over the source
# rather than an execution of the bundle, so the check needs no Node runtime and
# a stamp that stops matching fails loudly here rather than reporting agreement.
function Read-TsConst([string] $path, [string] $name) {
    $text = Get-Content -Raw -Path $path
    $m = [regex]::Match($text, "export\s+const\s+$name\s*=\s*'([^']*)'")
    if (-not $m.Success) {
        throw "Cannot read '$name' from $path. The standalone bundle's stamp is what the fingerprint records; a stamp this script cannot read is a sync that would silently record nothing."
    }
    $m.Groups[1].Value
}

function Read-JsonField([string] $path, [string] $name) {
    $text = Get-Content -Raw -Path $path
    $m = [regex]::Match($text, "`"$name`"\s*:\s*`"([^`"]*)`"")
    if (-not $m.Success) { throw "Cannot read '$name' from $path." }
    $m.Groups[1].Value
}

function Read-VocabularyFingerprint {
    $text = Get-Content -Raw -Path $themeSource
    $m = [regex]::Match($text, 'let\s+vocabularyFingerprint\s*=\s*"([^"]*)"')
    if (-not $m.Success) {
        throw "Cannot read `vocabularyFingerprint` from $themeSource - the fingerprint's whole job is to record it, so a value this script cannot read must fail rather than record an empty string."
    }
    $m.Groups[1].Value
}

# Escape one value for a JSON string literal. MUST agree with `jsonEscape` in
# Fingerprint.fs: a quote, a backslash, and every control character in the
# six-character backslash-u form with four lower-case hex digits.
#
# This function did not exist, and the writer interpolated raw values straight
# between quotes. No field carries a quote or a backslash TODAY, which is
# exactly why the omission was invisible - but every one of them is fed from
# somewhere else (an npm package name, a version string, a fingerprint, a hash),
# and the first that ever carries a backslash writes a file the reader beside it
# cannot parse, on a sync that reports success. Two writers of one format have to
# agree about the whole format, not about the part today's data occupies.
function ConvertTo-JsonStringValue([string] $value) {
    $sb = [System.Text.StringBuilder]::new()
    foreach ($ch in $value.ToCharArray()) {
        if ($ch -eq '"') { [void] $sb.Append('\"') }
        elseif ($ch -eq '\') { [void] $sb.Append('\\') }
        elseif ([int] $ch -lt 32) { [void] $sb.Append(('\u{0:x4}' -f [int] $ch)) }
        else { [void] $sb.Append($ch) }
    }
    $sb.ToString()
}

# The sidecar's canonical text. MUST agree byte for byte with
# Fingerprint.toJson in the F# package - the same six keys, the same order, two
# spaces of indent, a trailing newline, and the same escaping. Two writers of
# one format is a drift hazard, and the package's own round-trip test is what
# holds them together.
#
# The KEYS are literal identifiers here rather than escaped, because they are
# literal identifiers: the F# writer escapes them because it takes them as an
# argument, and this one cannot be handed a key at all.
function Format-Fingerprint($fp) {
    $lines = @(
        "  `"rendererPackage`": `"$(ConvertTo-JsonStringValue $fp.rendererPackage)`"",
        "  `"rendererVersion`": `"$(ConvertTo-JsonStringValue $fp.rendererVersion)`"",
        "  `"bundleVersion`": `"$(ConvertTo-JsonStringValue $fp.bundleVersion)`"",
        "  `"wireProfile`": `"$(ConvertTo-JsonStringValue $fp.wireProfile)`"",
        "  `"vocabularyFingerprint`": `"$(ConvertTo-JsonStringValue $fp.vocabularyFingerprint)`"",
        "  `"bundleSha256`": `"$(ConvertTo-JsonStringValue $fp.bundleSha256)`""
    )
    "{`n" + ($lines -join ",`n") + "`n}`n"
}

# ────────────────────────────────────────────────────────── SELF-TEST ────
#
# The writer's escaping and the sidecar's canonical SHAPE, against the format
# `Fingerprint.toJson` / `Fingerprint.parse` define. Exits before any sibling
# lookup: this half answers a question about two functions in this file.

if ($SelfTest) {
    $failures = @()

    function Assert-Equal($actual, $expected, $what) {
        if ($actual -cne $expected) {
            $script:failures += ("{0}`n    expected: {1}`n    actual:   {2}" -f $what, $expected, $actual)
        }
    }

    # The six escapes `Fingerprint.jsonEscape` produces. A quote and a backslash
    # are the two a real value could plausibly carry (an npm package name, a
    # path-ish version string); the control characters are the ones a writer
    # that only handled those two would emit RAW, producing a file no JSON
    # reader accepts.
    Assert-Equal (ConvertTo-JsonStringValue 'a"b') 'a\"b' 'a quote escapes'
    Assert-Equal (ConvertTo-JsonStringValue 'a\b') 'a\\b' 'a backslash escapes'
    Assert-Equal (ConvertTo-JsonStringValue "a`tb") 'a\u0009b' 'a tab escapes as \\u0009, never as \\t'
    Assert-Equal (ConvertTo-JsonStringValue "a`nb") 'a\u000ab' 'a newline escapes, with LOWER-CASE hex'
    Assert-Equal (ConvertTo-JsonStringValue "a`rb") 'a\u000db' 'a carriage return escapes'
    Assert-Equal (ConvertTo-JsonStringValue ([string][char] 0)) '\u0000' 'a NUL escapes'
    Assert-Equal (ConvertTo-JsonStringValue 'plain-0.1.0') 'plain-0.1.0' 'an ordinary value passes through untouched'

    # The canonical document: six keys, that order, two-space indent, trailing
    # newline. Pinned as WHOLE TEXT rather than key by key, because the thing
    # that has to agree with the F# writer is the bytes.
    $doc = Format-Fingerprint ([pscustomobject] @{
            rendererPackage       = '@fuaran-ui/renderer'
            rendererVersion       = '1.2.3'
            bundleVersion         = '0.1.0'
            wireProfile           = '1'
            vocabularyFingerprint = 'fv1:0123456789abcdef'
            bundleSha256          = 'ABC123'
        })

    $expectedDoc = @"
{
  "rendererPackage": "@fuaran-ui/renderer",
  "rendererVersion": "1.2.3",
  "bundleVersion": "0.1.0",
  "wireProfile": "1",
  "vocabularyFingerprint": "fv1:0123456789abcdef",
  "bundleSha256": "ABC123"
}

"@ -replace "`r`n", "`n"

    Assert-Equal ($doc -replace "`r`n", "`n") $expectedDoc 'the canonical sidecar document'

    # And a document whose values carry escapes is still parseable JSON with the
    # original values back - the round trip this writer's half never had.
    $awkward = Format-Fingerprint ([pscustomobject] @{
            rendererPackage       = 'pkg"with\quote'
            rendererVersion       = "1.0`t0"
            bundleVersion         = '0.1.0'
            wireProfile           = '1'
            vocabularyFingerprint = 'fv1:0123456789abcdef'
            bundleSha256          = 'ABC123'
        })

    try {
        $parsed = $awkward | ConvertFrom-Json
        Assert-Equal $parsed.rendererPackage 'pkg"with\quote' 'an escaped package name round-trips'
        Assert-Equal $parsed.rendererVersion "1.0`t0" 'an escaped control character round-trips'
    }
    catch {
        $failures += "the sidecar carrying escaped values is not parseable JSON: $_"
    }

    # Phase 1690 - the staleness guard, in BOTH directions.
    #
    # It runs here rather than in a test project because it is what decides
    # whether the byte check speaks at all: a guard that silently stopped firing
    # would restore the false-drift class, and one that fired always would
    # withdraw the strong check estate-wide. Both failures are invisible from a
    # green gate, so both are asserted on every gate run. Plain files with set
    # timestamps - no fuaran-ts, no build, milliseconds.
    $probe = Join-Path ([System.IO.Path]::GetTempPath()) ("sync-renderer-web-selftest-" + [guid]::NewGuid().ToString("n"))

    try {
        $probeSrc = Join-Path $probe "src"
        $probeNested = Join-Path $probeSrc "render"
        New-Item -ItemType Directory -Force -Path $probeNested | Out-Null

        $probeBundle = Join-Path $probe "fuaran-renderer.global.js"
        $probeSource = Join-Path $probeNested "core.tsx"
        $probeManifest = Join-Path $probe "package.json"

        Set-Content -LiteralPath $probeBundle -Value "bundle" -NoNewline
        Set-Content -LiteralPath $probeSource -Value "source" -NoNewline
        Set-Content -LiteralPath $probeManifest -Value "{}" -NoNewline

        $base = [datetime]::UtcNow.Date.AddDays(-10)
        (Get-Item -LiteralPath $probeSource).LastWriteTimeUtc = $base
        (Get-Item -LiteralPath $probeManifest).LastWriteTimeUtc = $base

        # Built AFTER its sources: current, so the byte check must still run.
        (Get-Item -LiteralPath $probeBundle).LastWriteTimeUtc = $base.AddHours(1)
        Assert-Equal (Test-BuiltBundleStale $probeBundle @($probeSrc, $probeManifest)) $false 'a bundle built after its sources is not stale'

        # Built BEFORE a source deep in the tree: the recursive walk is what
        # sees it, and this is the case that shipped a false drift report.
        (Get-Item -LiteralPath $probeSource).LastWriteTimeUtc = $base.AddHours(2)
        Assert-Equal (Test-BuiltBundleStale $probeBundle @($probeSrc, $probeManifest)) $true 'a bundle older than a NESTED source is stale'

        # And older than the manifest alone - a version bump with no rebuild.
        (Get-Item -LiteralPath $probeSource).LastWriteTimeUtc = $base
        (Get-Item -LiteralPath $probeManifest).LastWriteTimeUtc = $base.AddHours(2)
        Assert-Equal (Test-BuiltBundleStale $probeBundle @($probeSrc, $probeManifest)) $true 'a bundle older than package.json is stale'

        # Sources it cannot read answer "not stale": the guard WITHDRAWS a
        # check, so an unanswerable question must not withdraw one.
        Assert-Equal (Test-BuiltBundleStale $probeBundle @((Join-Path $probe "absent"))) $false 'unreadable sources do not make a bundle stale'

        # No bundle at all is the NOT CHECKED path already, not this one.
        Assert-Equal (Test-BuiltBundleStale (Join-Path $probe "absent.js") @($probeSrc)) $false 'an absent bundle is not reported stale'

        # The bundle inlines every workspace package the renderer depends on,
        # directly or through another, so a source written in ANY of them after
        # the build makes it stale too - not only the renderer's own sources.
        # A fake workspace: renderer -> ops (peer) -> schema (dependency), plus
        # a devDependency and an external package that the walk must not follow.
        $ws = Join-Path $probe "ws"
        $wsManifests = [ordered] @{
            "packages/renderer" = '{ "name": "@p/renderer", "dependencies": { "katex": "^0.16.0" }, "peerDependencies": { "@p/ops": "workspace:^", "react": "^19.0.0" }, "devDependencies": { "@p/ui": "workspace:*" } }'
            "packages/ops"      = '{ "name": "@p/ops", "dependencies": { "@p/schema": "workspace:^" } }'
            "packages/schema"   = '{ "name": "@p/schema" }'
            "packages/ui"       = '{ "name": "@p/ui" }'
        }

        foreach ($entry in $wsManifests.GetEnumerator()) {
            $dir = Join-Path $ws $entry.Key
            New-Item -ItemType Directory -Force -Path (Join-Path $dir "src") | Out-Null
            Set-Content -LiteralPath (Join-Path $dir "package.json") -Value $entry.Value -NoNewline
            Set-Content -LiteralPath (Join-Path $dir "src/index.ts") -Value "x" -NoNewline
            (Get-Item -LiteralPath (Join-Path $dir "package.json")).LastWriteTimeUtc = $base
            (Get-Item -LiteralPath (Join-Path $dir "src/index.ts")).LastWriteTimeUtc = $base
        }

        $wsRenderer = Join-Path $ws "packages/renderer"
        $wsBundle = Join-Path $wsRenderer "standalone/fuaran-renderer.global.js"
        New-Item -ItemType Directory -Force -Path (Split-Path $wsBundle -Parent) | Out-Null
        Set-Content -LiteralPath $wsBundle -Value "bundle" -NoNewline
        (Get-Item -LiteralPath $wsBundle).LastWriteTimeUtc = $base.AddHours(1)

        Assert-Equal (Test-BuiltBundleStale $wsBundle (Get-BundleSourcePaths $ws $wsRenderer)) $false 'a bundle built after every bundled package is not stale'

        # A dependency's dependency moved after the build: the case that shipped
        # a false drift report, with an ops-package change merged after a build.
        $wsSchemaSource = Join-Path $ws "packages/schema/src/index.ts"
        (Get-Item -LiteralPath $wsSchemaSource).LastWriteTimeUtc = $base.AddHours(2)
        Assert-Equal (Test-BuiltBundleStale $wsBundle (Get-BundleSourcePaths $ws $wsRenderer)) $true 'a bundle older than a TRANSITIVE workspace dependency is stale'
        (Get-Item -LiteralPath $wsSchemaSource).LastWriteTimeUtc = $base

        # A devDependency is not bundled; moving it must not withdraw the check.
        (Get-Item -LiteralPath (Join-Path $ws "packages/ui/src/index.ts")).LastWriteTimeUtc = $base.AddHours(2)
        Assert-Equal (Test-BuiltBundleStale $wsBundle (Get-BundleSourcePaths $ws $wsRenderer)) $false 'a devDependency moving does not make the bundle stale'
    }
    finally {
        Remove-Item -LiteralPath $probe -Recurse -Force -ErrorAction SilentlyContinue
    }

    if ($failures.Count -gt 0) {
        Write-Host ""
        Write-Error ("sync-renderer-web writer self-test: {0} failure(s):`n  {1}" -f $failures.Count, ($failures -join "`n  "))
        exit 1
    }

    Write-Host "sync-renderer-web writer self-test: the escaping and the canonical document agree with Fingerprint.fs, and the staleness guard fires in both directions."
    exit 0
}

if (-not $Sync) { $Check = $true }

$siblingPresent = Test-Path $rendererPkg
$bundleBuilt = Test-Path $builtBundle

# ─────────────────────────────────────────────────────────────── SYNC ────

if ($Sync) {
    if (-not $siblingPresent) {
        throw "fuaran-ts is not in this checkout ($rendererPkg). The bundle is produced there; a sync cannot invent it."
    }

    if (-not $SkipBuild) {
        Write-Host "Building the fuaran-ts standalone bundle..."
        Push-Location $tsRepo
        try {
            Invoke-Pnpm build
            if ($LASTEXITCODE -ne 0) { throw "pnpm build failed (exit $LASTEXITCODE)." }
        }
        finally { Pop-Location }
    }

    if (-not (Test-Path $builtBundle)) {
        throw "No standalone bundle at $builtBundle. Run without -SkipBuild, or build it with ``pnpm --filter @fuaran-ui/renderer run build:standalone``."
    }

    New-Item -ItemType Directory -Force -Path $contentDir | Out-Null

    # A byte copy, not a text copy: this is minified JavaScript and there is no
    # newline convention to honour. Copy-Item preserves the bytes exactly, which
    # is what makes the sync idempotent - run it twice and the second run writes
    # identical bytes and reports "already identical".
    Copy-Item -Path $builtBundle -Destination $embeddedBundle -Force

    # Phase 2445 - the manifest the bundle was built under, byte for byte. The
    # bundle's own bytes do not move when only the package version does, so a
    # version move is invisible to any comparison of bundles; the manifest is
    # the tracked file in fuaran-ts that DOES move, and `copies.json` declares
    # this copy of it so the workspace sweep names that file when it moves.
    Copy-Item -Path $tsPackageJson -Destination $embeddedManifest -Force

    $fp = [ordered] @{
        rendererPackage       = Read-JsonField $tsPackageJson "name"
        rendererVersion       = Read-JsonField $tsPackageJson "version"
        bundleVersion         = Read-TsConst $standaloneSrc "BUNDLE_VERSION"
        wireProfile           = Read-TsConst $standaloneSrc "WIRE_PROFILE"
        vocabularyFingerprint = Read-VocabularyFingerprint
        bundleSha256          = Get-Sha256 $embeddedBundle
    }

    # -NoNewline plus an explicit trailing newline in the text, and UTF8 with no
    # BOM: the F# reader is byte-comparing this file's own output on the next
    # check, so "what a PowerShell default happens to write" is not good enough.
    $text = Format-Fingerprint $fp
    [System.IO.File]::WriteAllText($embeddedFingerprint, $text, [System.Text.UTF8Encoding]::new($false))

    Write-Host ""
    Write-Host "Embedded renderer assets synced:"
    Write-Host ("  bundle      {0}  ({1:N0} bytes)" -f $embeddedBundle, (Get-Item $embeddedBundle).Length)
    Write-Host ("  manifest    {0}" -f $embeddedManifest)
    Write-Host ("  renderer    {0}@{1}" -f $fp.rendererPackage, $fp.rendererVersion)
    Write-Host ("  bundle      v{0}, wire profile {1}" -f $fp.bundleVersion, $fp.wireProfile)
    Write-Host ("  vocabulary  {0}" -f $fp.vocabularyFingerprint)
    Write-Host ("  sha256      {0}" -f $fp.bundleSha256)
    Write-Host ""
    Write-Host "Commit the three files in the same change-set as the renderer change that prompted the sync."
    exit 0
}

# ────────────────────────────────────────────────────────────── CHECK ────

$problems = @()

if (-not (Test-Path $embeddedBundle)) {
    $problems += "the embedded bundle is MISSING ($embeddedBundle). Run this script with -Sync."
}
if (-not (Test-Path $embeddedFingerprint)) {
    $problems += "the embedded fingerprint is MISSING ($embeddedFingerprint). Run this script with -Sync."
}
if (-not (Test-Path $embeddedManifest)) {
    $problems += "the recorded package manifest is MISSING ($embeddedManifest). Run this script with -Sync."
}

if ($problems.Count -eq 0) {
    $recordedVersion = Read-JsonField $embeddedFingerprint "rendererVersion"
    $recordedVocab = Read-JsonField $embeddedFingerprint "vocabularyFingerprint"
    $recordedProfile = Read-JsonField $embeddedFingerprint "wireProfile"
    $recordedSha = Read-JsonField $embeddedFingerprint "bundleSha256"
    $actualSha = Get-Sha256 $embeddedBundle

    Write-Host ("Embedded renderer  {0}@{1}, bundle sha256={2}" -f (Read-JsonField $embeddedFingerprint "rendererPackage"), $recordedVersion, $recordedSha)

    # The self-consistency check, which needs no sibling at all: does the
    # fingerprint describe the bytes sitting beside it? A hand-edited bundle is
    # the one drift that no amount of sibling checking would catch.
    if ($recordedSha -ne $actualSha) {
        $problems += "the fingerprint records sha256=$recordedSha but the embedded bundle hashes to $actualSha - the bundle was replaced without re-running this script."
    }

    # The same self-consistency for the recorded manifest: the sidecar's version
    # and the manifest's must name one release, or one of them was hand-edited.
    $manifestVersion = Read-JsonField $embeddedManifest "version"
    if ($manifestVersion -ne $recordedVersion) {
        $problems += "the fingerprint records renderer $recordedVersion but the recorded package manifest says $manifestVersion - one of them was replaced without re-running this script."
    }

    # The always-answerable half: the vocabulary the assets were synced against
    # versus the one this build's renderer emits.
    $currentVocab = Read-VocabularyFingerprint
    if ($recordedVocab -eq $currentVocab) {
        Write-Host ("  vocabulary  matches   {0}" -f $currentVocab)
    }
    else {
        $problems += "the assets were synced against class vocabulary '$recordedVocab' but Theme.vocabularyFingerprint is now '$currentVocab' - the shipped stylesheet and the renderer emitting the classes have parted company."
    }

    if ($siblingPresent) {
        $siblingVersion = Read-JsonField $tsPackageJson "version"
        $siblingProfile = Read-TsConst $standaloneSrc "WIRE_PROFILE"

        # Phase 2445 - the manifest, compared exactly as `copies.json` declares
        # it, so this gate and the workspace sweep answer one question. A version
        # move is the usual reason the bytes part, and is named as such.
        if ((Get-Sha256 $embeddedManifest) -eq (Get-Sha256 $tsPackageJson)) {
            Write-Host ("  renderer    matches   {0} (package manifest identical)" -f $siblingVersion)
        }
        elseif ($recordedVersion -ne $siblingVersion) {
            $problems += "the embedded bundle was built from @fuaran-ui/renderer $recordedVersion but the sibling is now $siblingVersion - re-sync."
        }
        else {
            $problems += "the renderer's package.json in the sibling has changed since the sync (the version is still $siblingVersion; a dependency, an entry point or the build script may have moved) - re-sync."
        }

        if ($recordedProfile -ne $siblingProfile) {
            $problems += "the embedded bundle stamps wire profile '$recordedProfile' but the sibling now stamps '$siblingProfile' - re-sync."
        }

        $bundleSources = Get-BundleSourcePaths $tsRepo $rendererPkg

        if ($bundleBuilt -and (Test-BuiltBundleStale $builtBundle $bundleSources)) {
            # Present, and disqualified. See Test-BuiltBundleStale above: this
            # artefact was built from sources that have since moved, so it
            # cannot answer for them - and the answer it WOULD give is a drift
            # claim whose remedy regresses the embedded copy.
            $builtAt = (Get-Item -LiteralPath $builtBundle -Force).LastWriteTimeUtc
            $sourcesAt = Get-NewestWriteTimeUtc $bundleSources

            Write-Host ("  bytes       NOT CHECKED - the standalone bundle in that checkout was built {0}Z and its sources (the renderer and the workspace packages it bundles) were written {1}Z, so it predates them" -f $builtAt.ToString("yyyy-MM-dd HH:mm"), $sourcesAt.ToString("yyyy-MM-dd HH:mm"))
            Write-Host ("              ({0})" -f $builtBundle)
            Write-Host "              To get the byte check back: rebuild it there (pnpm --filter @fuaran-ui/renderer run build:standalone), or set FUARAN_TS_ROOT to a checkout you own and have built."
        }
        elseif ($bundleBuilt) {
            # The strong check. Only available where the bundle has been built,
            # because it is a gitignored build output in fuaran-ts.
            $freshSha = Get-Sha256 $builtBundle
            if ($freshSha -eq $actualSha) {
                Write-Host "  bytes       identical to the built bundle"
            }
            else {
                $problems += "the embedded bundle differs from the freshly built one in fuaran-ts (embedded=$actualSha, built=$freshSha) - re-sync."
            }
        }
        else {
            # Reported, not silent: "nothing to check here" and "everything
            # checked" must not read alike.
            Write-Host "  bytes       NOT CHECKED - the fuaran-ts standalone bundle is not built in this checkout"
        }
    }
    else {
        Write-Host "  renderer    NOT CHECKED - fuaran-ts is absent from this checkout"
        Write-Host "  bytes       NOT CHECKED - fuaran-ts is absent from this checkout"
    }
}

if ($problems.Count -gt 0) {
    Write-Host ""
    Write-Error ("Embedded-renderer drift ({0}):`n  {1}`n`nThe embedded assets are GENERATED from fuaran-ts. Run ``pwsh ./scripts/sync-renderer-web.ps1 -Sync`` and commit the result in the same change-set as the change that prompted it." -f $problems.Count, ($problems -join "`n  "))
    exit 1
}

Write-Host ""
Write-Host "Embedded renderer assets are in sync."
exit 0
