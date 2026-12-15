#Requires -Version 7.0
<#
.SYNOPSIS
  Citable selected-lane test and stage selector for fuaran-dotnet (Phase 3191).

.DESCRIPTION
  Omits [CmdletBinding()] deliberately so --out does not collide with PowerShell's
  -OutVariable common parameter. Supports both diff mode (--base <sha> --head <sha>)
  and pre-flight path prediction mode (--paths <file>), with optional --declared <file>,
  --out <manifest>, and --repo <dir>.

  Emits strict Fuaran.Roadmap.Dispatch.Gating.Selection.ofJson-compatible UTF-8 (no BOM)
  JSON over test-suites.json, .fsproj/.csproj/.vbproj <ProjectReference> and cross-project
  <Compile|Content|EmbeddedResource|None> link edges, Fable subjects, and repo doc/asset rules.
#>

$ErrorActionPreference = 'Stop'

$baseSha = $null
$headSha = $null
$pathsFile = $null
$declaredFile = $null
$outFile = $null
$repoRoot = Split-Path -Parent $PSScriptRoot

$rawArgs = @($args)
$i = 0
while ($i -lt $rawArgs.Count) {
    $arg = [string]$rawArgs[$i]
    switch ($arg) {
        '--base' {
            if ($i + 1 -ge $rawArgs.Count) { Write-Error '--base requires a value'; exit 1 }
            $baseSha = [string]$rawArgs[$i + 1]; $i += 2
        }
        '--head' {
            if ($i + 1 -ge $rawArgs.Count) { Write-Error '--head requires a value'; exit 1 }
            $headSha = [string]$rawArgs[$i + 1]; $i += 2
        }
        '--paths' {
            if ($i + 1 -ge $rawArgs.Count) { Write-Error '--paths requires a value'; exit 1 }
            $pathsFile = [string]$rawArgs[$i + 1]; $i += 2
        }
        '--declared' {
            if ($i + 1 -ge $rawArgs.Count) { Write-Error '--declared requires a value'; exit 1 }
            $declaredFile = [string]$rawArgs[$i + 1]; $i += 2
        }
        '--out' {
            if ($i + 1 -ge $rawArgs.Count) { Write-Error '--out requires a value'; exit 1 }
            $outFile = [string]$rawArgs[$i + 1]; $i += 2
        }
        '--repo' {
            if ($i + 1 -ge $rawArgs.Count) { Write-Error '--repo requires a value'; exit 1 }
            $repoRoot = [string]$rawArgs[$i + 1]; $i += 2
        }
        default {
            Write-Error "Unknown argument: $arg"
            exit 1
        }
    }
}

$repoRoot = [IO.Path]::GetFullPath($repoRoot)
if (-not [string]::IsNullOrWhiteSpace($pathsFile) -and ($null -ne $baseSha -or $null -ne $headSha)) {
    Write-Error 'Pass either --paths <file> or --base <sha> --head <sha>, not both.'
    exit 1
}
if ([string]::IsNullOrWhiteSpace($pathsFile)) {
    if ([string]::IsNullOrWhiteSpace($baseSha) -or [string]::IsNullOrWhiteSpace($headSha)) {
        Write-Error 'Must specify either --paths <file> or both --base <sha> and --head <sha>.'
        exit 1
    }
}

$commandText = 'pwsh -NoProfile -File tools/select-tests.ps1' + $(if ($rawArgs.Count -gt 0) { ' ' + ($rawArgs -join ' ') } else { '' })

function ConvertTo-RepoRel([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return '' }
    $n = $path.Trim().Replace('\', '/')
    while ($n.StartsWith('./')) { $n = $n.Substring(2) }
    return $n.TrimStart('/')
}

function Test-GlobMatch([string]$pattern, [string]$path) {
    $pat = ConvertTo-RepoRel $pattern
    $p = ConvertTo-RepoRel $path
    if ([string]::IsNullOrEmpty($pat) -or [string]::IsNullOrEmpty($p)) { return $false }

    if ($pat.IndexOfAny(@('*', '?')) -lt 0) {
        return $p.Equals($pat, [StringComparison]::OrdinalIgnoreCase)
    }

    $sb = [System.Text.StringBuilder]::new('^')
    $idx = 0
    while ($idx -lt $pat.Length) {
        if ($idx + 2 -lt $pat.Length -and $pat.Substring($idx, 3) -eq '**/') {
            [void]$sb.Append('(?:.+/)?')
            $idx += 3
        }
        elseif ($idx + 1 -lt $pat.Length -and $pat.Substring($idx, 2) -eq '**') {
            [void]$sb.Append('.*')
            $idx += 2
        }
        elseif ($pat[$idx] -eq '*') {
            [void]$sb.Append('[^/]*')
            $idx += 1
        }
        elseif ($pat[$idx] -eq '?') {
            [void]$sb.Append('[^/]')
            $idx += 1
        }
        else {
            [void]$sb.Append([regex]::Escape($pat[$idx]))
            $idx += 1
        }
    }
    [void]$sb.Append('$')
    return [regex]::IsMatch($p, $sb.ToString(), [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
}

function Write-SelectionManifestJson {
    param(
        [AllowNull()] [string]$OutPath,
        [string]$BaseVal,
        [string]$HeadVal,
        [object[]]$UnitItems,
        [string[]]$SkippedItems,
        [string[]]$ForcingCheckedItems,
        [AllowNull()] $ForcedObj,
        [string]$CommandStr
    )

    $ms = [System.IO.MemoryStream]::new()
    try {
        $opts = [System.Text.Json.JsonWriterOptions]::new()
        $opts.Indented = $true
        $opts.Encoder = [System.Text.Encodings.Web.JavaScriptEncoder]::UnsafeRelaxedJsonEscaping
        $w = [System.Text.Json.Utf8JsonWriter]::new($ms, $opts)
        try {
            $w.WriteStartObject()
            $w.WriteString('base', $BaseVal)
            $w.WriteString('head', $HeadVal)

            $w.WriteStartArray('units')
            foreach ($u in $UnitItems) {
                $w.WriteStartObject()
                $w.WriteString('unit', [string]$u.unit)
                $w.WriteString('source', [string]$u.source)
                $w.WriteEndObject()
            }
            $w.WriteEndArray()

            $w.WriteStartArray('skipped')
            foreach ($s in $SkippedItems) { $w.WriteStringValue([string]$s) }
            $w.WriteEndArray()

            $w.WriteStartArray('forcingChecked')
            foreach ($f in $ForcingCheckedItems) { $w.WriteStringValue([string]$f) }
            $w.WriteEndArray()

            if ($null -ne $ForcedObj) {
                $w.WriteStartObject('forced')
                $w.WriteString('rule', [string]$ForcedObj.rule)
                $w.WriteString('path', [string]$ForcedObj.path)
                $w.WriteEndObject()
            }

            $w.WriteString('command', $CommandStr)
            $w.WriteEndObject()
            $w.Flush()
        }
        finally {
            $w.Dispose()
        }

        $json = [System.Text.Encoding]::UTF8.GetString($ms.ToArray()) + "`n"
        if (-not [string]::IsNullOrWhiteSpace($OutPath)) {
            $fullOut = [IO.Path]::GetFullPath($OutPath)
            $parent = Split-Path -Parent $fullOut
            if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path $parent)) {
                New-Item -ItemType Directory -Path $parent -Force | Out-Null
            }
            [System.IO.File]::WriteAllText($fullOut, $json, [System.Text.UTF8Encoding]::new($false))
        }
        else {
            [Console]::Write($json)
        }
    }
    finally {
        $ms.Dispose()
    }
}

# ---- Gather changed paths ---------------------------------------------------------------------
$changedPaths = [System.Collections.Generic.List[string]]::new()
$isDiffMode = [string]::IsNullOrWhiteSpace($pathsFile)

if (-not $isDiffMode) {
    if (-not (Test-Path $pathsFile)) {
        Write-Error "Paths file not found: $pathsFile"
        exit 1
    }
    $manifestBase = ''
    $manifestHead = 'paths'
    foreach ($line in [System.IO.File]::ReadAllLines($pathsFile)) {
        $norm = ConvertTo-RepoRel $line
        if (-not [string]::IsNullOrEmpty($norm)) { [void]$changedPaths.Add($norm) }
    }
}
else {
    $manifestBase = $baseSha
    $manifestHead = $headSha
    $diffLines = & git -C $repoRoot -c core.quotepath=false diff --name-only $baseSha $headSha 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Error ("git diff failed for {0}..{1}: {2}" -f $baseSha, $headSha, ($diffLines -join "`n"))
        exit 1
    }
    foreach ($line in $diffLines) {
        $norm = ConvertTo-RepoRel ([string]$line)
        if (-not [string]::IsNullOrEmpty($norm)) { [void]$changedPaths.Add($norm) }
    }
}

$declaredUnits = [System.Collections.Generic.List[string]]::new()
if (-not [string]::IsNullOrWhiteSpace($declaredFile)) {
    if (-not (Test-Path $declaredFile)) {
        Write-Error "Declared units file not found: $declaredFile"
        exit 1
    }
    foreach ($line in [System.IO.File]::ReadAllLines($declaredFile)) {
        $t = $line.Trim()
        if (-not [string]::IsNullOrEmpty($t)) { [void]$declaredUnits.Add($t) }
    }
}

# ---- Conservative forcing rules (must stay aligned with roadmap/.roadmap/config.json) ---------
$forcingRules = @(
    '*.props', '**/*.props',
    '*.targets', '**/*.targets',
    '*.slnx', '**/*.slnx',
    '*.sln', '**/*.sln',
    'global.json', 'nuget.config', 'NuGet.config', 'NuGet.Config',
    '.config/**', '.editorconfig', '**/.editorconfig', '.fantomasignore',
    'run.ps1', 'gate-reads.json', 'test-suites.json', 'tools/select-tests.ps1',
    'Build.fs', 'Build.fsproj', 'scripts/**',
    'proofs/**', 'tests/lanes/**',
    'validator-coverage.json', 'proofs.json', 'docs/tools/**',
    'src/Fuaran.UI/Types.fs', 'src/Fuaran.UI/Generated.fs', 'src/Fuaran.UI/Fuaran.fs',
    'src/Fuaran.UI.Idl/**'
)

foreach ($rule in $forcingRules) {
    foreach ($p in $changedPaths) {
        if (Test-GlobMatch $rule $p) {
            Write-SelectionManifestJson -OutPath $outFile -BaseVal $manifestBase -HeadVal $manifestHead `
                -UnitItems @() -SkippedItems @() -ForcingCheckedItems $forcingRules `
                -ForcedObj @{ rule = $rule; path = $p } -CommandStr $commandText
            exit 0
        }
    }
}

$fableRoots = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$notBuiltSet = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$knownFableLawProj = 'tests/fable-laws/FableLaws.fsproj'
if (Test-Path (Join-Path $repoRoot $knownFableLawProj)) { [void]$fableRoots.Add($knownFableLawProj) }

$gateReadsPath = Join-Path $repoRoot 'gate-reads.json'
if (Test-Path $gateReadsPath) {
    $grDoc = [System.IO.File]::ReadAllText($gateReadsPath) | ConvertFrom-Json
    if ($grDoc.builds) {
        foreach ($b in $grDoc.builds) {
            $bp = ConvertTo-RepoRel ([string]$b)
            if ($bp -match '\.(fs|cs|vb)proj$' -and $bp -ne 'Build.fsproj') {
                [void]$fableRoots.Add($bp)
            }
        }
    }
    if ($grDoc.notBuilt) {
        foreach ($nb in $grDoc.notBuilt) {
            $np = ConvertTo-RepoRel ([string]$nb.path)
            if (-not [string]::IsNullOrEmpty($np)) { [void]$notBuiltSet.Add($np) }
        }
    }
}

# In git diff mode, non-safe structural edits on built project files (e.g. PropertyGroup, PackageReference, Target, DefineConstants) force full.
function Get-ProjStructuralSignature([string]$xmlText) {
    try {
        [xml]$x = $xmlText
        $root = $x.DocumentElement
        if ($null -eq $root) { return '' }
        $parts = [System.Collections.Generic.List[string]]::new()
        [void]$parts.Add("SDK=$($root.GetAttribute('Sdk'))")
        $allowedItemNames = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($n in @('Compile', 'ProjectReference', 'InternalsVisibleTo', 'Content', 'EmbeddedResource', 'None')) {
            [void]$allowedItemNames.Add($n)
        }
        foreach ($child in $root.ChildNodes) {
            if ($child.NodeType -ne [System.Xml.XmlNodeType]::Element) { continue }
            if ($child.LocalName -eq 'ItemGroup') {
                foreach ($item in $child.ChildNodes) {
                    if ($item.NodeType -ne [System.Xml.XmlNodeType]::Element) { continue }
                    if (-not $allowedItemNames.Contains($item.LocalName)) {
                        [void]$parts.Add($item.OuterXml.Trim())
                    }
                }
            }
            else {
                [void]$parts.Add($child.OuterXml.Trim())
            }
        }
        return ($parts -join "`n")
    }
    catch {
        return ('__XML_ERROR__' + $xmlText)
    }
}

if ($isDiffMode) {
    foreach ($p in $changedPaths) {
        if ($p -match '\.(fs|cs|vb)proj$' -and -not $notBuiltSet.Contains($p)) {
            $baseObj = & git -C $repoRoot show "${baseSha}:${p}" 2>$null
            $baseExit = $LASTEXITCODE
            $headObj = & git -C $repoRoot show "${headSha}:${p}" 2>$null
            $headExit = $LASTEXITCODE
            if ($baseExit -eq 0 -and $headExit -eq 0) {
                $baseSig = Get-ProjStructuralSignature (($baseObj -join "`n"))
                $headSig = Get-ProjStructuralSignature (($headObj -join "`n"))
                if ($baseSig -ne $headSig) {
                    Write-SelectionManifestJson -OutPath $outFile -BaseVal $manifestBase -HeadVal $manifestHead `
                        -UnitItems @() -SkippedItems @() -ForcingCheckedItems $forcingRules `
                        -ForcedObj @{ rule = '*.fsproj (structural edit)'; path = $p } -CommandStr $commandText
                    exit 0
                }
            }
        }
    }
}

# ---- Load roster & build project graph dynamically from repository ----------------------------
$suitesJsonPath = Join-Path $repoRoot 'test-suites.json'
if (-not (Test-Path $suitesJsonPath)) {
    Write-Error "test-suites.json not found at $suitesJsonPath"
    exit 1
}
$suitesDoc = [System.IO.File]::ReadAllText($suitesJsonPath) | ConvertFrom-Json
$rosterProjects = [System.Collections.Generic.List[string]]::new()
$suiteSet = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$stemToSuite = @{}
foreach ($s in $suitesDoc.suites) {
    $sp = ConvertTo-RepoRel ([string]$s.project)
    if ($suiteSet.Add($sp)) {
        [void]$rosterProjects.Add($sp)
        $stem = [IO.Path]::GetFileNameWithoutExtension($sp)
        if (-not $stemToSuite.ContainsKey($stem)) { $stemToSuite[$stem] = $sp }
    }
}

$skipDirNames = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($sd in @('.git', 'bin', 'obj', 'node_modules', 'fable_modules', '.vs', 'TestResults')) {
    [void]$skipDirNames.Add($sd)
}

$allProjectFiles = [System.Collections.Generic.List[System.IO.FileInfo]]::new()
$dirQueue = [System.Collections.Generic.Stack[string]]::new()
$dirQueue.Push($repoRoot)
while ($dirQueue.Count -gt 0) {
    $curDir = $dirQueue.Pop()
    foreach ($fp in [System.IO.Directory]::EnumerateFiles($curDir)) {
        if ($fp -match '\.(fs|cs|vb)proj$') {
            [void]$allProjectFiles.Add([System.IO.FileInfo]::new($fp))
        }
    }
    foreach ($subDir in [System.IO.Directory]::EnumerateDirectories($curDir)) {
        $leaf = [System.IO.Path]::GetFileName($subDir)
        if (-not $skipDirNames.Contains($leaf)) {
            $dirQueue.Push($subDir)
        }
    }
}

$projectMeta = [System.Collections.Generic.List[hashtable]]::new()
$reverseDeps = @{}
$linkRules = [System.Collections.Generic.List[hashtable]]::new()

foreach ($pf in $allProjectFiles) {
    $projRel = ConvertTo-RepoRel ([IO.Path]::GetRelativePath($repoRoot, $pf.FullName))
    $projDirFull = [IO.Path]::GetDirectoryName($pf.FullName)
    $projDirRel = ConvertTo-RepoRel ([IO.Path]::GetRelativePath($repoRoot, $projDirFull))
    if ($projDirRel -eq '.') { $projDirRel = '' }

    $rawXml = [System.IO.File]::ReadAllText($pf.FullName)
    if (-not $notBuiltSet.Contains($projRel) -and ($rawXml -match 'PackagePath="fable\\"|FABLE_COMPILER')) {
        [void]$fableRoots.Add($projRel)
    }

    try {
        [xml]$xml = $rawXml
    }
    catch {
        continue
    }

    $projectMeta.Add(@{
        Project = $projRel
        Dir = $projDirRel
        DirLen = $projDirRel.Length
    })

    foreach ($node in $xml.SelectNodes('//ProjectReference/@Include')) {
        $refRaw = ([string]$node.Value).Trim()
        if ([string]::IsNullOrEmpty($refRaw)) { continue }
        $refFull = [IO.Path]::GetFullPath((Join-Path $projDirFull $refRaw))
        if ($refFull.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {
            $targetRel = ConvertTo-RepoRel ([IO.Path]::GetRelativePath($repoRoot, $refFull))
            if (-not $reverseDeps.ContainsKey($targetRel)) {
                $reverseDeps[$targetRel] = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            }
            [void]$reverseDeps[$targetRel].Add($projRel)
        }
    }

    foreach ($tag in @('Compile', 'Content', 'EmbeddedResource', 'None')) {
        foreach ($node in $xml.SelectNodes("//$tag/@Include")) {
            $incRaw = ([string]$node.Value).Trim()
            if ([string]::IsNullOrEmpty($incRaw) -or $incRaw.Contains('$(')) { continue }
            $normInc = $incRaw.Replace('\', '/')
            if (-not ($normInc.StartsWith('..') -or $normInc.Contains('/'))) { continue }
            $hasWildcard = $normInc.IndexOfAny(@('*', '?')) -ge 0
            $probeSeg = if ($hasWildcard) {
                $normInc.Substring(0, $normInc.IndexOfAny(@('*', '?')))
            } else { $normInc }
            $probeDir = if ([string]::IsNullOrEmpty($probeSeg)) { '' } else { Split-Path -Parent $probeSeg }
            $baseFull = [IO.Path]::GetFullPath((Join-Path $projDirFull $(if ([string]::IsNullOrEmpty($probeDir)) { '.' } else { $probeDir })))
            if (-not $baseFull.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) { continue }

            $leafName = if ($hasWildcard) { Split-Path -Leaf $normInc } else { $null }
            $fullResolved = if ($hasWildcard) {
                $relPrefix = ConvertTo-RepoRel ([IO.Path]::GetRelativePath($repoRoot, $baseFull))
                if ([string]::IsNullOrEmpty($relPrefix) -or $relPrefix -eq '.') { $leafName } else { "$relPrefix/$leafName" }
            }
            else {
                ConvertTo-RepoRel ([IO.Path]::GetRelativePath($repoRoot, [IO.Path]::GetFullPath((Join-Path $projDirFull $incRaw))))
            }

            $outsideDir = [string]::IsNullOrEmpty($projDirRel) -or (
                -not $fullResolved.Equals($projDirRel, [StringComparison]::OrdinalIgnoreCase) -and
                -not $fullResolved.StartsWith("$projDirRel/", [StringComparison]::OrdinalIgnoreCase)
            )
            if ($outsideDir) {
                [void]$linkRules.Add(@{ Pattern = $fullResolved; Consumer = $projRel })
            }
        }
    }
}

$sortedByDir = $projectMeta | Sort-Object -Property DirLen -Descending

function Get-OwningProject([string]$relPath) {
    foreach ($entry in $sortedByDir) {
        $d = [string]$entry.Dir
        if ([string]::IsNullOrEmpty($d)) {
            if ($relPath.IndexOf('/') -lt 0) { return [string]$entry.Project }
        }
        elseif ($relPath.Equals($d, [StringComparison]::OrdinalIgnoreCase) -or $relPath.StartsWith("$d/", [StringComparison]::OrdinalIgnoreCase)) {
            return [string]$entry.Project
        }
    }
    return $null
}

# Source precedence: declared (4) > diffed (3) > derived (2) > always (1)
$selectedMap = @{}
$sourceRank = @{ 'always' = 1; 'derived' = 2; 'diffed' = 3; 'declared' = 4 }

function Add-SelectedUnit([string]$unitName, [string]$src) {
    if ([string]::IsNullOrWhiteSpace($unitName)) { return }
    if ($selectedMap.ContainsKey($unitName)) {
        if ($sourceRank[$src] -gt $sourceRank[$selectedMap[$unitName]]) {
            $selectedMap[$unitName] = $src
        }
    }
    else {
        $selectedMap[$unitName] = $src
    }
}

function Expand-ProjectCone([string]$startProject, [string]$directSourceForOwnerSuite) {
    if ([string]::IsNullOrWhiteSpace($startProject)) { return }
    $visited = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $q = [System.Collections.Generic.Queue[string]]::new()
    [void]$visited.Add($startProject)
    $q.Enqueue($startProject)

    if ($suiteSet.Contains($startProject)) {
        Add-SelectedUnit $startProject $directSourceForOwnerSuite
    }
    if ($fableRoots.Contains($startProject)) {
        $fSrc = if ($startProject.StartsWith('tests/fable-', [StringComparison]::OrdinalIgnoreCase) -or
                    $startProject.StartsWith('tests/core-fable/', [StringComparison]::OrdinalIgnoreCase)) { $directSourceForOwnerSuite } else { 'derived' }
        Add-SelectedUnit 'fable-check' $fSrc
    }

    while ($q.Count -gt 0) {
        $cur = $q.Dequeue()
        if (-not $reverseDeps.ContainsKey($cur)) { continue }
        foreach ($dep in $reverseDeps[$cur]) {
            if ($visited.Add($dep)) {
                $q.Enqueue($dep)
                if ($suiteSet.Contains($dep)) { Add-SelectedUnit $dep 'derived' }
                if ($fableRoots.Contains($dep)) { Add-SelectedUnit 'fable-check' 'derived' }
            }
        }
    }
}

# Explicit doc/asset/fixture rules matching repository readers (GateReadsCensusTests & Build.fs)
$docAssetRules = @(
    @{ Pattern = 'src/Fuaran.UI.Cli/Scaffold.fs'; Units = @('fable-check') }
    @{ Pattern = 'src/Fuaran.UI.Renderer/content/**'; Units = @('content-js', 'DriftChecks', 'src/Fuaran.UI.Renderer.Web.Tests/Fuaran.UI.Renderer.Web.Tests.fsproj', 'src/Fuaran.UI.ServerDriven.Tests/Fuaran.UI.ServerDriven.Tests.fsproj', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.Design.Tests/Fuaran.UI.Design.Tests.fsproj') }
    @{ Pattern = 'src/Fuaran.UI.Renderer.Web/content/**'; Units = @('content-js', 'DriftChecks', 'src/Fuaran.UI.Renderer.Web.Tests/Fuaran.UI.Renderer.Web.Tests.fsproj', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj') }
    @{ Pattern = 'tests/content-js/**'; Units = @('content-js') }
    @{ Pattern = 'copies.json'; Units = @('DriftChecks', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.Program.Server.Tests/Fuaran.UI.Program.Server.Tests.fsproj', 'src/Fuaran.UI.Renderer.Web.Tests/Fuaran.UI.Renderer.Web.Tests.fsproj') }
    @{ Pattern = 'tests/decoder-parity/**'; Units = @('src/Fuaran.UI.JsonDecode.Tests/Fuaran.UI.JsonDecode.Tests.fsproj', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'fable-check') }
    @{ Pattern = 'docs/DECODER-ROBUSTNESS.md'; Units = @('src/Fuaran.UI.JsonDecode.Tests/Fuaran.UI.JsonDecode.Tests.fsproj', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'fable-check') }
    @{ Pattern = 'SANITIZATION.md'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.MVU.Tests/Fuaran.UI.MVU.Tests.fsproj', 'src/Fuaran.UI.Renderer.Server.Tests/Fuaran.UI.Renderer.Server.Tests.fsproj', 'src/Fuaran.UI.Giraffe.Tests/Fuaran.UI.Giraffe.Tests.fsproj') }
    @{ Pattern = 'docs/ADAPTIVE-CARD-PROJECTION.md'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.Renderer.Server.Tests/Fuaran.UI.Renderer.Server.Tests.fsproj') }
    @{ Pattern = 'docs/AI_AUTHORING_GUIDE.md'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.AiTools.Tests/Fuaran.UI.AiTools.Tests.fsproj') }
    @{ Pattern = 'docs/ERROR_CODES.md'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.Idl.Tests/Fuaran.UI.Idl.Tests.fsproj', 'src/Fuaran.UI.Analyzers.Tests/Fuaran.UI.Analyzers.Tests.csproj', 'src/Fuaran.UI.Analyzers.VisualBasic.Tests/Fuaran.UI.Analyzers.VisualBasic.Tests.csproj') }
    @{ Pattern = 'docs/VOCABULARY.md'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.Idl.Tests/Fuaran.UI.Idl.Tests.fsproj') }
    @{ Pattern = 'docs/core-conformance.md'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'fable-check') }
    @{ Pattern = 'docs/HOST-STYLING-CHECKLIST.md'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj') }
    @{ Pattern = 'docs/prompt-pack/**'; Units = @('DriftChecks', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.AiTools.Tests/Fuaran.UI.AiTools.Tests.fsproj') }
    @{ Pattern = 'docs/prompt-pack-lenient/**'; Units = @('DriftChecks', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj') }
    @{ Pattern = 'docs/prompt-pack-variants/**'; Units = @('DriftChecks', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj') }
    @{ Pattern = 'samples/apply-demo/**'; Units = @('fable-check', 'src/Fuaran.UI.Ops.Tests/Fuaran.UI.Ops.Tests.fsproj') }
    @{ Pattern = 'samples/catalog/**'; Units = @('src/Fuaran.UI.Catalog.Tests/Fuaran.UI.Catalog.Tests.fsproj', 'src/Fuaran.UI.Design.Tests/Fuaran.UI.Design.Tests.fsproj', 'src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj') }
    @{ Pattern = 'samples/themes/**'; Units = @('src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj', 'src/Fuaran.UI.Cli.Tests/Fuaran.UI.Cli.Tests.fsproj', 'src/Fuaran.UI.Design.Tests/Fuaran.UI.Design.Tests.fsproj') }
    @{ Pattern = 'tests/core-fable/**'; Units = @('fable-check') }
    @{ Pattern = 'tests/fable-*/**'; Units = @('fable-check') }
)

foreach ($p in $changedPaths) {
    $owner = Get-OwningProject $p
    if ($null -ne $owner) {
        Expand-ProjectCone $owner 'diffed'
    }

    foreach ($lr in $linkRules) {
        if (Test-GlobMatch ([string]$lr.Pattern) $p) {
            Expand-ProjectCone ([string]$lr.Consumer) 'derived'
        }
    }

    foreach ($dr in $docAssetRules) {
        if (Test-GlobMatch ([string]$dr.Pattern) $p) {
            foreach ($u in $dr.Units) {
                if ($u -eq 'content-js' -and $p.StartsWith('tests/content-js/', [StringComparison]::OrdinalIgnoreCase)) {
                    Add-SelectedUnit $u 'diffed'
                }
                elseif ($u -eq 'fable-check' -and ($p.StartsWith('tests/fable-', [StringComparison]::OrdinalIgnoreCase) -or $p.StartsWith('tests/core-fable/', [StringComparison]::OrdinalIgnoreCase))) {
                    Add-SelectedUnit $u 'diffed'
                }
                elseif ($u -eq 'DriftChecks' -and $p.Equals('copies.json', [StringComparison]::OrdinalIgnoreCase)) {
                    Add-SelectedUnit $u 'diffed'
                }
                else {
                    Add-SelectedUnit $u 'derived'
                }
            }
        }
    }
}

# ---- Always-on non-suite fast/drift stage guards ----------------------------------------------
$alwaysStages = @('validator-coverage', 'codes-check', 'content-js', 'DriftChecks')
foreach ($stage in $alwaysStages) {
    Add-SelectedUnit $stage 'always'
}

# ---- Declared units (honored verbatim so Selection.refusal stands) ----------------------------
$extraDeclared = [System.Collections.Generic.List[string]]::new()
$knownStages = @('fable-check', 'validator-coverage', 'codes-check', 'content-js', 'DriftChecks')
foreach ($d in $declaredUnits) {
    $normD = ConvertTo-RepoRel $d
    if ($suiteSet.Contains($normD)) {
        Add-SelectedUnit $normD 'declared'
    }
    elseif ($normD -in $knownStages) {
        Add-SelectedUnit $normD 'declared'
    }
    elseif ($stemToSuite.ContainsKey($d)) {
        Add-SelectedUnit $d 'declared'
        if (-not $extraDeclared.Contains($d)) { [void]$extraDeclared.Add($d) }
        Add-SelectedUnit $stemToSuite[$d] 'derived'
    }
    else {
        Add-SelectedUnit $d 'declared'
        if (-not $extraDeclared.Contains($d)) { [void]$extraDeclared.Add($d) }
    }
}

# ---- Materialize deterministic units and skipped arrays ---------------------------------------
$unitsOut = [System.Collections.Generic.List[object]]::new()
$skippedOut = [System.Collections.Generic.List[string]]::new()

foreach ($sp in $rosterProjects) {
    if ($selectedMap.ContainsKey($sp)) {
        [void]$unitsOut.Add(@{ unit = $sp; source = $selectedMap[$sp] })
    }
    else {
        [void]$skippedOut.Add($sp)
    }
}

if ($selectedMap.ContainsKey('fable-check')) {
    [void]$unitsOut.Add(@{ unit = 'fable-check'; source = $selectedMap['fable-check'] })
}
else {
    [void]$skippedOut.Add('fable-check')
}

foreach ($stage in $alwaysStages) {
    [void]$unitsOut.Add(@{ unit = $stage; source = $selectedMap[$stage] })
}

foreach ($ed in $extraDeclared) {
    [void]$unitsOut.Add(@{ unit = $ed; source = $selectedMap[$ed] })
}

Write-SelectionManifestJson -OutPath $outFile -BaseVal $manifestBase -HeadVal $manifestHead `
    -UnitItems $unitsOut.ToArray() -SkippedItems $skippedOut.ToArray() `
    -ForcingCheckedItems $forcingRules -ForcedObj $null -CommandStr $commandText
exit 0
