#Requires -Version 7.0
<#
.SYNOPSIS
  The go-red proof for `fable-check.ps1`'s DERIVED portability set (Phase 1606).

.DESCRIPTION
  The gate beside this file no longer carries a list of projects: it derives one from the tree, and
  the whole claim it makes is that a package shipping `fable\` sources is compiled WITHOUT ANYONE
  EDITING A LIST. A claim of that shape is only worth what its falsification is worth — a
  derivation that silently selected nothing would report a green portability stage forever, and
  read exactly like a working one.

  So this script builds a scratch package tree under `.selftest/`, points the gate's `-SrcRoot` at
  it, and asserts four things:

    1. A clean scratch package that ships `fable\` sources is DERIVED AS AN ENTRY and compiles —
       so a red result below is the defect and not the harness.
    2. The same package carrying a Fable-only defect — a `#if FABLE_COMPILER` arm naming something
       that does not exist, which is exactly the shape Fuaran.UI 0.78.0 shipped — FAILS the gate,
       with no list edited anywhere. This is the phase's acceptance criterion, executed.
    3. Of two packages REFERENCED by a gated entry, the one with no conditional arm is covered
       transitively rather than entered (the rule that keeps the entry set small) and the one with
       an arm is entered on its own account (the rule that compiles it under its OWN properties).
    4. A `<FablePortabilityExemption>` holds a package out AND is echoed by name, so an exemption
       cannot be a silent one.

  THE CONTENT-ADDRESSED SKIP (Phase 1619) is proved here too, and for the same reason one step
  sharper: a cache that returns a stale green is worse than no cache, so the claim worth
  falsifying is not "it skips" but "a changed input MISSES". Five more assertions, end to end
  through real Fable compiles rather than through the address function alone:

    5. In a NARROW lane a second run over an unchanged tree is SKIPPED BY ADDRESS, with the address
       printed — and the first run was not, so the skip is a state that was reached rather than one
       that was always there.
    6. A one-byte edit to a TRANSITIVELY-REFERENCED source — a file the entry does not name and
       which is not itself an entry — makes the narrow lane recompile the entry.
    7. The FULL lane compiles with a matching record present: it writes addresses and consults
       none, so the skip is structurally unreachable on the lane a release cites.
    8. A RED compile clears the record, so restoring the tree to a state that once passed still
       recompiles rather than standing on the earlier green.

  THE CONCURRENCY, THE TIMINGS AND THE BUDGET (Phase 1620) are proved here too, and the claim
  worth falsifying is again not the cheerful one. That compiles run at once is easy to assert and
  says nothing; what matters is that a RED compile is still named when its output arrives
  interleaved with three others', that the stage's cost is reported per compile, and that the
  declared budget can actually go off — a budget nothing can breach is not a budget:

    9.  The stage names the degree it ran at, and two independent entries run concurrently.
    10. Every compile appears in the timing table with its wall-clock and Fable's own `parsed`
        figure, under a coverage line saying how many ran and how many were skipped.
    11. A compile that fails UNDER CONCURRENCY is still named, and the stage exits non-zero —
        while its concurrent sibling is still reported as having compiled. Asserted over the
        run that already carries a defective entry, which is a genuinely concurrent one now.
    12. A stage past its budget WARNS, names the largest contributors, says which budget it read,
        and STILL EXITS 0. Driven through `FUARAN_FABLE_BUDGET_SECONDS`, which exists for exactly
        this: the alternative to an override is a warning nobody can reach.
    13. `FUARAN_FABLE_PARALLELISM=1` runs the compiles in sequence — the lane the
        before/after measurement recorded beside the budget was taken on — and an UNREADABLE
        value falls back to the default rather than to one, because the safety direction here is
        "run the stage", never "fail deciding how to".

  THE CHOICE OF DEGREE (Phase 3257), over supplied readings rather than this machine's, because the
  claim is about machines this one is not. The gate's own function is lifted out of the script by the
  parser and called; nothing is compiled, so these run first:

    13a. Plenty of memory leaves the cap in charge; little lowers the degree and names memory; less
         than one compile's worth still gives 1; an unreadable figure drops the bound, never the run.
    13b. The job count, the cap and the cores are each named when they are the tightest.
    13c. The override beats the cap and the memory, `1` is still sequential, and it never exceeds the
         job count.

  THE POOL (Phase 3258), lifted the same way and run over test doubles, because the property at risk is
  that a job's failure is lost among the others:

    13d. A step that fails is named with its command and its exit code, the steps after it do not run,
         and the jobs beside it are still reported.
    13e. A job that returns nothing is a failure naming its leg, and does not take the others with it.
    13f. Every step that ran prints one line as it ends, and the output is then reported whole, leg by
         leg, in the order the legs were queued.
    13g. Two jobs that would write one directory, or one inside the other, never start.

  FABLE'S OWN COMPILATION SEMANTICS, AND THE GROUPING REFUSAL (Phase 1621). Two properties of
  `dotnet fable` that this stage's DESIGN rests on and that nothing had ever executed. They are
  compiled directly rather than through the gate, over their own scratch root, because the claims
  are about Fable and not about the derivation:

    14. An ENTRY's `Nullable` governs a MEMBER's sources, OVERRIDING the member's own setting. This
        is the premise of the derivation's rule (b) and of the whole portability stage, and it had
        lived only in a comment in `Fuaran.UI.ServerDriven.fsproj` since 2026-07-29.
    15. A package whose `#if FABLE_COMPILER` arm borrows a namespace it has not declared a
        reference to FAILS when that package is entered ALONE — the Fuaran.UI 0.78.0 shape, and
        exactly what the per-entry compile buys.
    16. The SAME member is MASKED inside a multi-reference entry, and CAUGHT by the same entry with
        its members declared the other way round. Fable flattens the graph into one compilation
        that does not enforce boundaries between members, so the outcome turns on source order
        alone. That is why Phase 1621 shipped no grouping of entries by property signature: it
        would have re-opened the hole this stage exists to close. If either half ever flips,
        Fable's semantics have changed and grouping may have become sound — which is the point of
        asserting it rather than writing it down.

  THE CLIENT RENDER SUITE'S LEG (Phase 2550), over the REAL tree, because its subject is the renderer:

    17. Unplanted, the leg runs every case of `tests/fable-render/` green and the stage is green.
    18. A memo whose decision never hits, 19. a `dangerouslySetInnerHTML` object built per emit, and
    20. a markdown sink whose markup differs per render are each planted in the COMPILED renderer
        (`FUARAN_FABLE_RENDER_PLANT`, read by the leg and passed to `drive.mjs --plant`). Each must
        turn the stage red with the render leg as its one failure and the catching case named, and
        none may disturb the recorded green of the unplanted tree. Each is a real Fable compile.

  The go-red proof for the ADDRESS FUNCTION itself — that the hash moves with the sources, the
  Fable tool version and the entry's properties — is `fable-check.ps1 -ProveAddressing`, which
  compiles nothing, costs milliseconds, and therefore runs inside the gate on every invocation
  that could skip. It is exercised here as well so a single command covers both halves.

  It is NOT part of the gate. It compiles scratch projects with Fable (tens of seconds) to prove a
  property of the gate rather than of the repo, which is a different question asked at a different
  cadence — the posture the workspace's own `surface-guard.tests.ps1` takes. Run it when
  `fable-check.ps1`'s derivation changes:

      pwsh -NoProfile -File tests/fable-laws/fable-check.tests.ps1

  EXIT 0 = every assertion held.
#>
[CmdletBinding()]
param(
    # Keep the scratch tree for inspection after the run.
    [switch] $KeepScratch
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$gate = Join-Path $PSScriptRoot 'fable-check.ps1'
$scratch = Join-Path $PSScriptRoot '.selftest'
# A SECOND scratch root, for the Fable-semantics assertions (Phase 1621). Separate from
# `$scratch` because the derivation RECURSES: a probe project under `.selftest/` would join
# the gated set and move the counts the assertions above pin.
$semantics = Join-Path $PSScriptRoot '.selftest-semantics'
$failures = New-Object System.Collections.Generic.List[string]

function New-ScratchProject {
    <#
      One scratch package: an fsproj that packs its sources under `fable\` (which is what puts it
      in the derived set) plus one source file. `$references` names sibling scratch projects, so a
      test can build the reference shape it wants to assert about.
    #>
    param(
        [string] $name,
        [string] $source,
        [string[]] $references = @(),
        [string] $exemption = ''
    )

    $dir = Join-Path $scratch $name
    New-Item -ItemType Directory -Force -Path $dir | Out-Null

    $referenceItems = ($references | ForEach-Object {
            "    <ProjectReference Include=`"..\$_\$_.fsproj`" />"
        }) -join "`n"

    $exemptionProperty =
    if ($exemption) {
        "  <PropertyGroup>`n    <FablePortabilityExemption>$exemption</FablePortabilityExemption>`n  </PropertyGroup>"
    }
    else { '' }

    @"
<?xml version="1.0" encoding="utf-8"?>
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IsPackable>true</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <Content Include="**\*.fsproj;**\*.fs" Exclude="**\*.fs.js;**\bin\**;**\obj\**" PackagePath="fable\" />
  </ItemGroup>
$exemptionProperty
  <ItemGroup>
    <Compile Include="Library.fs" />
  </ItemGroup>
  <ItemGroup>
$referenceItems
    <PackageReference Include="FSharp.Core" />
  </ItemGroup>
  <Target Name="SelfTestLogRestore" BeforeTargets="Restore" Condition="'`$(FABLE_CHECK_SELFTEST_RESTORE_LOG)' != ''">
    <WriteLinesToFile File="`$(FABLE_CHECK_SELFTEST_RESTORE_LOG)" Lines="`$(MSBuildProjectName) crack=`$(SkipCompilerExecution)" />
  </Target>
</Project>
"@ | Set-Content -Path (Join-Path $dir "$name.fsproj") -Encoding utf8NoBOM

    $source | Set-Content -Path (Join-Path $dir 'Library.fs') -Encoding utf8NoBOM
}

function New-SemanticsProject {
    <#
      One project for the Fable-semantics assertions at the end of this script. IN-REPO on purpose:
      these must resolve the SAME governing `Directory.Build.props` and central package versions the
      real entries do, or the property claim they make is about a tree nothing in this repo has. In
      their OWN directory rather than `.selftest/`, so they never join the derivation the assertions
      above count over.
    #>
    param(
        [string] $name,
        [string] $source,
        [string[]] $references = @(),
        [string] $properties = ''
    )

    $dir = Join-Path $semantics $name
    New-Item -ItemType Directory -Force -Path $dir | Out-Null

    $referenceItems = ($references | ForEach-Object {
            "    <ProjectReference Include=`"..\$_\$_.fsproj`" />"
        }) -join "`n"

    @"
<?xml version="1.0" encoding="utf-8"?>
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IsPackable>false</IsPackable>
$properties
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Library.fs" />
  </ItemGroup>
  <ItemGroup>
$referenceItems
    <PackageReference Include="FSharp.Core" />
  </ItemGroup>
</Project>
"@ | Set-Content -Path (Join-Path $dir "$name.fsproj") -Encoding utf8NoBOM

    $source | Set-Content -Path (Join-Path $dir 'Library.fs') -Encoding utf8NoBOM
}

function Invoke-FableDirect {
    <#
      `dotnet fable` on one project, WITHOUT the gate. The claim under test is a property of Fable
      itself rather than of the derivation, and routing it through `fable-check.ps1` would put the
      gate's own selection between the question and the answer. Assignment, never a pipe — the
      standing rule, because a pipe reports the last command's status and a red compile then reads
      as a pass, which is the one answer an assertion like this must never give.
    #>
    param([string] $name)

    $out = Join-Path ([IO.Path]::GetTempPath()) "fable-semantics-$name"
    Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
    try {
        $text = & dotnet fable (Join-Path (Join-Path $semantics $name) "$name.fsproj") -o $out --noCache 2>&1
        $exit = $LASTEXITCODE
    }
    finally {
        Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
    }
    [pscustomobject]@{ Exit = $exit; Text = (@($text | ForEach-Object { [string] $_ }) -join "`n") }
}

function Invoke-Gate {
    # The lane travels the way it travels in production — through `FUARAN_TEST_LANE`, which
    # `run.ps1` sets around the stage — rather than through a parameter this script would be the
    # only caller of. Default `full`, so the derivation assertions below run under the lane that
    # never skips and read exactly as they did before Phase 1619.
    #
    # `$environment` carries the stage's other two knobs the same way — `FUARAN_FABLE_BUDGET_SECONDS`
    # and `FUARAN_FABLE_PARALLELISM`, which `run.ps1` and a workflow would also set through the
    # environment. Each is restored afterwards, so no assertion can condition the next one.
    param([string[]] $extraArguments = @(), [string] $lane = 'full', [hashtable] $environment = @{})
    $previousLane = $env:FUARAN_TEST_LANE
    $env:FUARAN_TEST_LANE = $lane
    $previousEnvironment = @{}
    foreach ($name in $environment.Keys) {
        $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $environment[$name])
    }
    try {
        # Never piped — the same rule the gate itself states about `dotnet fable`: a pipe would
        # report the last command's status and a red gate would read as a pass, which is the one
        # answer this script must never give.
        $output = & pwsh -NoProfile -File $gate -SrcRoot $scratch -SkipLaws @extraArguments 2>&1
        $exit = $LASTEXITCODE
    }
    finally {
        foreach ($name in $previousEnvironment.Keys) {
            [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name])
        }
        if ($null -eq $previousLane) { Remove-Item Env:FUARAN_TEST_LANE -ErrorAction SilentlyContinue }
        else { $env:FUARAN_TEST_LANE = $previousLane }
    }
    [pscustomobject]@{ Exit = $exit; Text = ($output | Out-String) }
}

function Assert {
    param([string] $what, [bool] $held, [string] $detail = '')
    if ($held) {
        Write-Host "  ok   $what" -ForegroundColor Green
    }
    else {
        Write-Host "  FAIL $what" -ForegroundColor Red
        if ($detail) { Write-Host $detail -ForegroundColor DarkGray }
        $failures.Add($what)
    }
}

# ── 13a-13c. The choice of degree, over supplied readings (Phase 3257) ──
#
# The function and the two numbers it reads are taken from the gate's own source, so this asserts
# the rule the stage runs and not a copy of it. Expectations are stated in multiples of those
# numbers, so a new measurement moves them without an edit here.

Write-Host '── fable-check choice of parallelism ──────────────────────' -ForegroundColor Cyan

$gateAst = [Management.Automation.Language.Parser]::ParseFile($gate, [ref] $null, [ref] $null)
foreach ($wanted in 'function Get-CompileParallelism ', '$FableStageMaxParallelCompiles = ', '$FableCompilePeakMB = ',
    '$LegTailLines = ', 'function Get-ExitMeaning ', 'function Get-HostMemory ', 'function Get-HostPressure ', 'function Write-LegFailure ', 'function Invoke-Leg ',
    'function Add-Timing ', 'function Get-FableTiming ',
    'function Add-Job ', 'function Get-SharedWrite ', 'function Invoke-Pool ', 'function Get-LegResult ', 'function Receive-Leg ') {
    $found = @($gateAst.EndBlock.Statements | Where-Object { $_.Extent.Text.StartsWith($wanted) })
    if ($found.Count -ne 1) { throw "expected one top-level '$wanted' in $gate, found $($found.Count)" }
    . ([scriptblock]::Create($found[0].Extent.Text))
}

function Assert-Parallelism {
    param([string] $what, [int] $degree, [string] $bound, [int] $count, [object] $freeMB, [int] $cores = 64, [string] $override)
    $previous = $env:FUARAN_FABLE_PARALLELISM
    $env:FUARAN_FABLE_PARALLELISM = $override
    try { $chosen = Get-CompileParallelism -Count $count -FreeMB $freeMB -Cores $cores }
    finally { $env:FUARAN_FABLE_PARALLELISM = $previous }
    Assert "$what`: $degree, set by $bound" (($chosen.Degree -eq $degree) -and ($chosen.Bound -eq $bound)) `
        "got $($chosen.Degree), set by $($chosen.Bound) ($($chosen.Readings))"
}

$cap = $FableStageMaxParallelCompiles
$plenty = 100 * $FableCompilePeakMB

Assert-Parallelism 'plenty of memory' $cap 'cap' -count 23 -freeMB $plenty
Assert-Parallelism 'little memory' 2 'memory' -count 23 -freeMB (3 * $FableCompilePeakMB - 1)
Assert-Parallelism 'less memory than one compile needs' 1 'memory' -count 23 -freeMB ($FableCompilePeakMB - 1)
Assert-Parallelism 'no free memory at all, which is a reading' 1 'memory' -count 23 -freeMB 0
Assert-Parallelism 'unreadable memory' $cap 'cap' -count 23 -freeMB $null
Assert-Parallelism 'unreadable memory on a small machine' 2 'cores' -count 23 -freeMB $null -cores 2
Assert-Parallelism 'fewer jobs than the cap' 1 'job count' -count 1 -freeMB $plenty
Assert-Parallelism 'the override beats the cap and the memory' ($cap + 3) 'FUARAN_FABLE_PARALLELISM' -count 23 -freeMB 0 -override "$($cap + 3)"
Assert-Parallelism 'the override of 1' 1 'FUARAN_FABLE_PARALLELISM' -count 23 -freeMB $plenty -override ' 1 '
Assert-Parallelism 'an override past the job count' 2 'job count' -count 2 -freeMB $plenty -override '12'
Assert-Parallelism 'an unparseable override' 2 'memory' -count 23 -freeMB (2 * $FableCompilePeakMB) -override 'not-a-number'
Assert-Parallelism 'a non-positive override' $cap 'cap' -count 23 -freeMB $plenty -override '0'

# ── 13d-13g. The pool, over test doubles (Phase 3258) ──
#
# The gate's own functions again, given jobs that are one-line children. Nothing is compiled.

Write-Host '── fable-check pool ───────────────────────────────────────' -ForegroundColor Cyan

function New-DoubleStep([string] $leg, [string] $command) {
    @{ Leg = $leg; Exe = 'pwsh'; Arguments = @('-NoProfile', '-Command', $command) }
}

function Invoke-PoolDouble {
    # Queues each `@{ Steps; Writes }`, runs the pool two at a time and reports `$report`, as the stage
    # does. The lists are this function's own, so the failures asserted on are not this script's.
    param([hashtable[]] $queue, [string[]] $report)
    $scriptRoot = $PSScriptRoot
    $failures = New-Object System.Collections.Generic.List[string]
    $timings = New-Object System.Collections.Generic.List[object]
    $jobs = New-Object System.Collections.Generic.List[object]
    foreach ($job in $queue) { Add-Job @job }
    $text = . {
        $results = Invoke-Pool -Jobs $jobs -Degree 2
        foreach ($leg in $report) { [void] (Receive-Leg $leg -Row $leg -State 'ran') }
    } *>&1 | ForEach-Object { [string] $_ }
    [pscustomobject]@{ Text = $text -join "`n"; Failures = $failures -join "`n"; Rows = @($timings | ForEach-Object { "$($_.Label) $($_.State)" }) }
}

$pool = Invoke-PoolDouble -report 'slow', 'red', 'quick' -queue @(
    @{ Steps = @(New-DoubleStep 'slow' 'Start-Sleep 3; "one from slow"; "two from slow"') }
    @{ Steps = (New-DoubleStep 'red' '"about to fail"; exit 7'), (New-DoubleStep 'after red' '"must not run"') }
    @{ Steps = @(New-DoubleStep 'quick' '"one from quick"') }
)
Assert 'a failing leg is named with its exit code' ($pool.Failures -match '(?m)^red FAILED \(exit 7 ') $pool.Failures
Assert 'and with its command' ($pool.Text -match '(?s)LEG FAILED: red\s+command : pwsh -NoProfile -Command "about to fail"; exit 7') $pool.Text
Assert 'it is the only failure, and a FAILED row beside its siblings' `
(($pool.Failures -split "`n").Count -eq 1 -and ($pool.Rows -join ', ') -eq 'slow ran, red FAILED, quick ran') "$($pool.Rows -join ', ')`n$($pool.Failures)"
Assert 'a step after a failed one does not run' ($pool.Text -notmatch 'after red|must not run"?\s*$') $pool.Text
Assert 'each step that ran prints one line as it ends' `
(@([regex]::Matches($pool.Text, '(?m)^\s+\[\d/4\] finished (slow|red|quick) \(exit [07], [\d.]+s\)')).Count -eq 3) $pool.Text
Assert 'the output is whole and in queue order, though the first leg ended last' `
($pool.Text -match '(?s)finished quick.*finished slow.*one from slow\s+two from slow.*one from quick') $pool.Text

# A runspace that dies leaves no result. The pool hands its runspaces the text of `Invoke-Leg`, so this one,
# which throws for a single leg, reaches the runspace that leg runs in.
$lost = & {
    function Invoke-Leg {
        param([string] $Exe, [string[]] $Arguments, [switch] $Quiet)
        if ($Exe -eq 'dies') { throw 'the runspace died' }
        [pscustomobject]@{ Exit = 0; Seconds = 1; Output = @("ran $Exe"); Command = $Exe }
    }
    Invoke-PoolDouble -report 'lost', 'kept' -queue @{ Steps = @(@{ Leg = 'lost'; Exe = 'dies'; Arguments = @('now') }) }, @{ Steps = @(@{ Leg = 'kept'; Exe = 'lives'; Arguments = @() }) }
}
Assert 'a leg that returns nothing is a failure naming the leg' `
($lost.Failures -match '^lost FAILED \(exit none .*the concurrent job returned no result') "$($lost.Failures)`n$($lost.Text)"
Assert 'and the job beside it is still reported' `
(($lost.Rows -join ', ') -eq 'lost NO RESULT, kept ran' -and $lost.Text -match 'ran lives') "$($lost.Rows -join ', ')`n$($lost.Text)"

function Assert-Writes {
    param([string] $what, [bool] $refused, [string[]] $first, [string[]] $second)
    $step = @(@{ Leg = 'a double'; Exe = 'pwsh'; Arguments = @('-NoProfile', '-Command', 'exit 0') })
    $message = ''
    try { [void] (Invoke-PoolDouble -report @() -queue @{ Steps = $step; Writes = $first }, @{ Steps = $step; Writes = $second }) }
    catch { $message = $_.Exception.Message }
    Assert $what (($message -match '^two jobs would write one directory: ') -eq $refused) "message: '$message'"
}

$tempRoot = [IO.Path]::GetTempPath()
Assert-Writes 'two jobs writing one directory never start' $true (Join-Path $tempRoot 'a'), (Join-Path $tempRoot 'b') (Join-Path $tempRoot 'x' '..' 'b')
Assert-Writes 'nor one writing inside the other''s' $true (Join-Path $tempRoot 'a') (Join-Path $tempRoot 'a' 'obj')
Assert-Writes 'directories that only share a prefix are two directories' $false (Join-Path $tempRoot 'a') (Join-Path $tempRoot 'a-2')

# No conditional arm at all — so this package is in the gate's scope only through the reference
# graph, which is precisely what assertion 3 measures.
$plainSource = @'
module SelfTest.Plain

let describe () = "plain"
'@

# A package whose `#if FABLE_COMPILER` arm is FINE. The .NET build compiles the `#else` arm, so
# both pipelines are happy — which is the control the defective case is measured against.
$cleanSource = @'
module SelfTest.Clean

#if FABLE_COMPILER
let describe () = "fable"
#else
let describe () = "dotnet"
#endif
'@

# The Fuaran.UI 0.78.0 shape, reduced: an arm naming something that does not exist. Invisible to
# `dotnet build` (which compiles only the `#else` arm) and to any Fable compile that does not enter
# this project.
$defectiveSource = @'
module SelfTest.Defective

#if FABLE_COMPILER
let describe () = NoSuchModule.noSuchValue ()
#else
let describe () = "dotnet"
#endif
'@

Remove-Item -Recurse -Force $scratch -ErrorAction SilentlyContinue

try {
    Write-Host ''
    Write-Host '── fable-check derivation: go-red proof ──────────────────' -ForegroundColor Cyan

    # ── 1 + 3 + 4. The control: one entry, one project covered through it, one exemption. ──
    New-ScratchProject -name 'SelfTest.Leaf' -source $plainSource
    New-ScratchProject -name 'SelfTest.Armed' -source $cleanSource
    New-ScratchProject -name 'SelfTest.Root' -source $cleanSource -references @('SelfTest.Leaf', 'SelfTest.Armed')
    New-ScratchProject -name 'SelfTest.Held' -source $defectiveSource `
        -exemption 'Held out on purpose, to prove an exemption is honoured and echoed.'

    $listed = Invoke-Gate -extraArguments @('-List')

    Assert 'the derivation runs over a scratch tree' ($listed.Exit -eq 0) $listed.Text
    Assert 'the referencing package is an entry' ($listed.Text -match 'SelfTest\.Root\.fsproj\s*\(') $listed.Text
    Assert 'an arm-free referenced package is covered, not entered' `
    ($listed.Text -notmatch 'SelfTest\.Leaf\.fsproj\s*\(') $listed.Text
    Assert 'an arm-carrying referenced package is entered on its own account' `
    ($listed.Text -match 'SelfTest\.Armed\.fsproj\s*\(conditional arm\)') $listed.Text
    Assert 'every gated package is covered' ($listed.Text -match 'covered: 3 of 3 gated') $listed.Text
    Assert 'the exemption is echoed with its reason' `
    ($listed.Text -match 'prove an exemption is honoured') $listed.Text

    # Every scratch fsproj logs each Restore it runs, with `SkipCompilerExecution` — a property a
    # Fable crack passes and the stage's own restore does not — so the log says WHO restored.
    $restoreLog = Join-Path $scratch 'restore.log'
    $green = Invoke-Gate -environment @{ FABLE_CHECK_SELFTEST_RESTORE_LOG = $restoreLog }
    Assert 'a clean scratch tree passes the gate' ($green.Exit -eq 0) $green.Text

    # Every crack used to restore its entry's closure, so concurrent compiles restored a shared
    # project at once and raced on its `obj/*.nuget.g.props` ("already exists"). The stage now
    # restores serially before the compiles and compiles `--noRestore`: restores happened, and
    # none of them was a crack's.
    $restores = @(if (Test-Path $restoreLog) { Get-Content $restoreLog })
    Assert 'the stage restores its entries before compiling them' `
    ($restores.Count -ge 2) ($restores -join "`n")
    Assert 'no concurrent compile restores (each crack runs --noRestore)' `
    (@($restores | Where-Object { $_ -match 'crack=True' }).Count -eq 0) ($restores -join "`n")

    # That run cracked SelfTest.Armed twice at once: it is an entry AND SelfTest.Root references it.
    # A crack used to rewrite two files in the `obj/` of every project of its closure, so two concurrent
    # cracks of one referenced project raced on them ("being used by another process"). The stage turns
    # both off for its pool; neither may appear anywhere in the scratch tree.
    $rewritten = @(Get-ChildItem -Path $scratch -Recurse -File -Include 'ILLink.Substitutions.xml', '*.assets.cache' -ErrorAction SilentlyContinue)
    Assert 'concurrent cracks write no ILLink.Substitutions.xml or assets cache into a shared obj/' `
    ($rewritten.Count -eq 0) (($rewritten | ForEach-Object FullName) -join "`n")

    # ── 2. The proof. One source file changes; no list anywhere does. ──
    $defectiveSource | Set-Content -Path (Join-Path $scratch 'SelfTest.Root/Library.fs') -Encoding utf8NoBOM

    $red = Invoke-Gate
    Assert 'a Fable-only defect fails the gate with no list edit' ($red.Exit -ne 0) $red.Text
    Assert 'the failure names the offending project' `
    ($red.Text -match 'SelfTest\.Root.*FAILED|FAILED.*SelfTest\.Root') $red.Text

    # ── 5-8. The content-addressed skip (Phase 1619). ──
    #
    # What is worth falsifying here is not that a skip happens — that is easy and useless — but
    # that a CHANGED INPUT MISSES, that the full lane cannot reach the skip at all, and that a red
    # run does not leave a green behind. Each assertion below is a state the run before it was NOT
    # in, so none of them can pass vacuously.

    Write-Host ''
    Write-Host '── fable-check content address: go-red proof ─────────────' -ForegroundColor Cyan

    $proofText = (& pwsh -NoProfile -File $gate -ProveAddressing 2>&1 | Out-String)
    Assert "the address function's own go-red proof holds" ($LASTEXITCODE -eq 0) $proofText

    # Phase 2253: a leg that dies under load must be named, not reported as a bare exit status. The
    # proof kills a child, exits one with a status of its own and names a command that does not
    # exist, and requires each account to carry the leg, command, exit, elapsed time, timeout
    # verdict and output tail. Compiles nothing.
    $legProofText = (& pwsh -NoProfile -File $gate -ProveLegDiagnostics 2>&1 | Out-String)
    Assert "the leg diagnostics' own go-red proof holds" ($LASTEXITCODE -eq 0) $legProofText

    $cleanSource | Set-Content -Path (Join-Path $scratch 'SelfTest.Root/Library.fs') -Encoding utf8NoBOM

    # Records outlive a run — they sit under the system temp root, keyed by the source root — so a
    # previous invocation of THIS script would otherwise hand the first assertion a skip and it
    # would fail for the wrong reason. The gate names the store rather than leaving it unguessable.
    $probe = Invoke-Gate -extraArguments @('-Addresses')
    $recordRoot = ((($probe.Text -split "`r?`n") | Where-Object { $_ -like 'records *' } | Select-Object -First 1) -replace '^records\s+', '').Trim()
    Assert 'the gate names its record store' ([bool] $recordRoot) $probe.Text
    if ($recordRoot) { Remove-Item -Recurse -Force -LiteralPath $recordRoot -ErrorAction SilentlyContinue }

    $first = Invoke-Gate -lane 'fast'
    Assert 'the narrow lane compiles when nothing is recorded' `
    (($first.Exit -eq 0) -and ($first.Text -match 'fable .*SelfTest\.Root') -and ($first.Text -cnotmatch 'SKIPPED BY ADDRESS')) $first.Text

    $second = Invoke-Gate -lane 'fast'
    Assert 'the narrow lane skips an unchanged compile by address' `
    (($second.Exit -eq 0) -and ($second.Text -cmatch 'SKIPPED BY ADDRESS.*SelfTest\.Root')) $second.Text
    Assert 'the skip prints the address it matched' ($second.Text -match 'address [0-9a-f]{64}') $second.Text
    Assert 'the skip invokes no compile at all' ($second.Text -cnotmatch '(?m)^\s+fable ') $second.Text

    # (a) One byte, in a file the entry does not name and which is not itself an entry — the only
    # route to it is the transitive reference graph.
    Add-Content -LiteralPath (Join-Path $scratch 'SelfTest.Leaf/Library.fs') -Value '// one byte'

    $edited = Invoke-Gate -lane 'fast'
    Assert 'a one-byte edit to a transitively-referenced .fs makes the narrow lane recompile' `
    (($edited.Exit -eq 0) -and ($edited.Text -match 'fable .*SelfTest\.Root')) $edited.Text
    # The discriminator: if everything recompiled, the assertion above would hold for a gate whose
    # address is a constant. An entry the edit cannot reach must still skip.
    Assert 'an entry that edit cannot reach still skips' `
    ($edited.Text -cmatch 'SKIPPED BY ADDRESS.*SelfTest\.Armed') $edited.Text

    # (c) Every record now matches the tree, which is precisely the state in which the full lane
    # must compile anyway.
    $full = Invoke-Gate -lane 'full'
    Assert 'the full lane compiles with matching records present' `
    (($full.Exit -eq 0) -and ($full.Text -cnotmatch 'SKIPPED BY ADDRESS')) $full.Text
    Assert 'the full lane compiles every entry' `
    (($full.Text -match 'fable .*SelfTest\.Root') -and ($full.Text -match 'fable .*SelfTest\.Armed')) $full.Text

    # A red run must delete the record rather than merely decline to write one. Restoring the file
    # below gives back the EXACT bytes whose green was recorded a moment ago, so a surviving record
    # would match and serve a skip.
    $defectiveSource | Set-Content -Path (Join-Path $scratch 'SelfTest.Root/Library.fs') -Encoding utf8NoBOM
    $failedNarrow = Invoke-Gate -lane 'fast'
    Assert 'the narrow lane still fails on a Fable-only defect' ($failedNarrow.Exit -ne 0) $failedNarrow.Text

    $cleanSource | Set-Content -Path (Join-Path $scratch 'SelfTest.Root/Library.fs') -Encoding utf8NoBOM
    $restored = Invoke-Gate -lane 'fast'
    Assert 'a red compile cleared the record, so the restored tree recompiles' `
    (($restored.Exit -eq 0) -and ($restored.Text -match 'fable .*SelfTest\.Root') -and ($restored.Text -cnotmatch 'SKIPPED BY ADDRESS.*SelfTest\.Root')) $restored.Text

    # ── The scratch output root is per TREE ──────────────────────────────────
    #
    # The portability root lives outside the repo (MAX_PATH), and the stage WIPES it at start. With
    # a fixed leaf that made every worktree share one directory, so two gates running at once
    # deleted each other's output mid-compile — surfacing as path exceptions and cascading F#
    # errors naming `Fuaran.Core.*`, which read as a portability break and are not one (Phase 1605;
    # 1619's fold hit the same collision from the other side).
    #
    # The discriminator is a SECOND COPY of the gate at a different path, run over the SAME
    # `-SrcRoot`. Same sources, different tree: the address records may legitimately be shared,
    # the scratch output must not be. A constant leaf passes the first assertion and fails this one.
    $rootOf = {
        param([string] $text)
        if ($text -match '(?m)^\s*output root:\s*(.+?)\s*$') { $Matches[1] } else { '' }
    }

    $hereRoot = & $rootOf $restored.Text
    Assert 'the portability stage reports its output root' ($hereRoot -ne '') $restored.Text
    Assert 'the output root carries a tree key rather than a bare fixed name' `
    ($hereRoot -match 'fuaran-fable-portability-[0-9a-f]{12}$') $hereRoot

    $otherTree = Join-Path ([IO.Path]::GetTempPath()) ("fable-check-tree-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $otherTree | Out-Null
    try {
        Copy-Item -Path (Join-Path $PSScriptRoot '*.ps1') -Destination $otherTree -Force
        $previousLane = $env:FUARAN_TEST_LANE
        $env:FUARAN_TEST_LANE = 'full'
        try {
            $elsewhere = & pwsh -NoProfile -File (Join-Path $otherTree 'fable-check.ps1') -SrcRoot $scratch -SkipLaws 2>&1 | Out-String
        }
        finally {
            if ($null -eq $previousLane) { Remove-Item Env:FUARAN_TEST_LANE -ErrorAction SilentlyContinue }
            else { $env:FUARAN_TEST_LANE = $previousLane }
        }

        $thereRoot = & $rootOf $elsewhere
        Assert 'a copy of the gate at another path reports its own output root' ($thereRoot -ne '') $elsewhere
        Assert 'two trees over the same sources get DIFFERENT scratch roots' `
        (($hereRoot -ne '') -and ($thereRoot -ne '') -and ($hereRoot -ne $thereRoot)) "here=$hereRoot there=$thereRoot"
    }
    finally {
        Remove-Item -Recurse -Force $otherTree -ErrorAction SilentlyContinue
    }

    # ── 9-13. Concurrency, timings and the declared budget (Phase 1620) ──
    #
    # `$full` and `$red` above are re-read rather than re-run: both were full-lane runs over the
    # two-entry scratch tree, which is exactly a concurrent run, and `$red` is the one that carries
    # a defective entry. Re-running them to assert a second property of the same run would cost two
    # more real Fable compiles and prove less, since the interesting claim is about THAT run.

    Write-Host ''
    Write-Host '── fable-check concurrency, timings, budget: go-red proof ──' -ForegroundColor Cyan

    # The default degree follows the machine's free memory, so a run on a full one is not held to a
    # number: what is asserted is that the stage says what it ran at and what set it.
    $choice = '(?m)^\s+parallelism (\d+) over 2 job\(s\), set by (job count|cap|cores|memory) \('
    $degree, $bound = if ($full.Text -match $choice) { [int] $Matches[1], $Matches[2] } else { 0, '' }
    Assert 'the stage names the degree it ran at and the bound that set it' ($degree -gt 0) $full.Text
    Assert 'two independent entries run concurrently unless memory or cores forbid it' `
    (($degree -eq 2) -or ($bound -in 'memory', 'cores')) "parallelism $degree, set by $bound"

    Assert 'every compile gets a timing row carrying Fable own parse figure' `
    (($full.Text -match '(?m)^\s+[\d.]+s\s+parsed\s+\d+ms\s+emitted\s+\d+ms\s+compiled\s+.*SelfTest\.Root') -and
        ($full.Text -match '(?m)^\s+[\d.]+s\s+parsed\s+\d+ms\s+emitted\s+\d+ms\s+compiled\s+.*SelfTest\.Armed')) $full.Text
    Assert 'the timing table carries a coverage line' `
    ($full.Text -match '2 compile\(s\) performed, 0 skipped') $full.Text
    Assert 'a run inside its budget says so and warns about nothing' `
    (($full.Text -match 'within the declared budget of \d+s') -and ($full.Text -cnotmatch 'BUDGET EXCEEDED')) $full.Text

    # 11. The property concurrency puts at risk: a red compile whose output arrived interleaved.
    Assert 'a compile that fails under concurrency is named in the failure list' `
    ($red.Text -match '(?m)^\s+Fable portability compile \S*SelfTest\.Root\S* FAILED \(exit ') $red.Text
    Assert 'and the stage still exits non-zero' ($red.Exit -ne 0) $red.Text
    Assert 'while its concurrent sibling is still reported as compiled' `
    ($red.Text -match '(?m)^\s+[\d.]+s\s+parsed.*compiled\s+.*SelfTest\.Armed') $red.Text
    Assert 'and the failing compile is a FAILED row rather than a missing one' `
    ($red.Text -match '(?m)^\s+[\d.]+s\s+parsed.*FAILED\s+.*SelfTest\.Root') $red.Text

    # 12. The budget, made to go off. Warn-only is the whole posture, so BOTH halves are asserted:
    # the warning appears AND the stage is still green.
    $overBudget = Invoke-Gate -lane 'full' -environment @{ FUARAN_FABLE_BUDGET_SECONDS = '0.5' }
    Assert 'a stage past its budget WARNS' ($overBudget.Text -match 'BUDGET EXCEEDED') $overBudget.Text
    # Both of these are anchored INSIDE the warning block, not merely somewhere in the output: the
    # budget figure also appears in the `within the ... budget` line and a bare `<n>s SelfTest...`
    # matches every row of the timing table, so the loose spellings passed with the warning
    # suppressed. A budget assertion that holds when the budget cannot fire is the vacuous green
    # this whole file exists to refuse.
    Assert 'the warning says which budget it read' `
    ($overBudget.Text -match 'BUDGET EXCEEDED.*FUARAN_FABLE_BUDGET_SECONDS budget of 0\.5s') $overBudget.Text
    Assert 'the warning names the largest contributors' `
    ($overBudget.Text -match '(?s)BUDGET EXCEEDED.*rather than as a grown one\):\s+[\d.]+s\s+\S*SelfTest\.') $overBudget.Text
    Assert 'the budget is warn-only: the stage is still green' ($overBudget.Exit -eq 0) $overBudget.Text

    # 13. The parallelism override, and its unreadable-value fallback.
    $sequential = Invoke-Gate -lane 'full' -environment @{ FUARAN_FABLE_PARALLELISM = '1' }
    Assert 'FUARAN_FABLE_PARALLELISM=1 runs the compiles in sequence' `
    (($sequential.Exit -eq 0) -and ($sequential.Text -match '(?m)^\s+parallelism 1 over 2 job\(s\), set by FUARAN_FABLE_PARALLELISM')) $sequential.Text

    $garbled = Invoke-Gate -lane 'full' -environment @{ FUARAN_FABLE_PARALLELISM = 'not-a-number' }
    Assert 'an unreadable parallelism override falls back to the default choice' `
    (($garbled.Exit -eq 0) -and ($garbled.Text -match $choice)) $garbled.Text

    # ── 14-16. Fable's own compilation semantics, and the grouping refusal (Phase 1621) ──
    #
    # Two properties of `dotnet fable` that this stage's DESIGN rests on, executed here rather than
    # asserted in prose. See "ONE ENTRY PER PROPERTY SIGNATURE" in `fable-check.ps1`'s header for
    # the measurement these came from.
    #
    # Compiled directly rather than through the gate, and over their own scratch root: the claims
    # are about Fable, not about the derivation, and a probe routed through `-SrcRoot` would put the
    # gate's own selection between the question and the answer.

    Write-Host ''
    Write-Host '── fable compilation semantics: the grouping refusal ─────' -ForegroundColor Cyan

    # A member that declares nullness OFF for itself and offends against nullness. Under `dotnet
    # build` it compiles; the only thing that can make it fail is an ENTRY that overrides it.
    New-SemanticsProject -name 'Semantics.Offender' -properties '    <Nullable>disable</Nullable>' -source @'
module Semantics.Offender

let takes (s: string) = s.Length
let call () = takes (null: string)
'@

    New-SemanticsProject -name 'Semantics.EntryOff' -references @('Semantics.Offender') `
        -properties '    <Nullable>disable</Nullable>' -source "module Semantics.EntryOff`n`nlet marker = `"off`"`n"

    New-SemanticsProject -name 'Semantics.EntryOn' -references @('Semantics.Offender') `
        -properties '    <Nullable>enable</Nullable>' -source "module Semantics.EntryOn`n`nlet marker = `"on`"`n"

    # 14. The premise of the derivation's rule (b), and of this whole stage: an ENTRY's properties
    # govern a MEMBER's sources. It has been in this repo's comments since 2026-07-29 (the
    # Renderer.Core-via-ServerDriven note in `Fuaran.UI.ServerDriven.fsproj`) and nothing ran it.
    # The member here declares `disable` FOR ITSELF, so a pass under `EntryOn` would mean the
    # member's own setting won — which is the reading this stage would be worthless under.
    $entryOff = Invoke-FableDirect 'Semantics.EntryOff'
    $entryOn = Invoke-FableDirect 'Semantics.EntryOn'

    Assert 'a member compiles under an entry whose Nullable agrees with its own' `
    ($entryOff.Exit -eq 0) $entryOff.Text
    Assert "an ENTRY's Nullable governs a MEMBER's sources, overriding the member's own setting" `
    (($entryOn.Exit -ne 0) -and ($entryOn.Text -match 'Semantics\.Offender.*3261')) $entryOn.Text

    # A member whose `#if FABLE_COMPILER` arm names a namespace it has NOT declared a reference to
    # — the Fuaran.UI 0.78.0 shape (four bare `JVal` / `JStr` uses with no `open Fuaran.Core`),
    # reduced. `dotnet build` cannot see it: it compiles only the `#else` arm.
    New-SemanticsProject -name 'Semantics.Borrowed' -source "module Semantics.Borrowed`n`nlet value = 42`n"

    New-SemanticsProject -name 'Semantics.Borrower' -source @'
module Semantics.Borrower

#if FABLE_COMPILER
let describe () = string Semantics.Borrowed.value
#else
let describe () = "dotnet"
#endif
'@

    # The two synthetic group entries a signature-grouping would have generated, differing in
    # NOTHING but the order their members are declared in.
    New-SemanticsProject -name 'Semantics.GroupMasking' -references @('Semantics.Borrower', 'Semantics.Borrowed') `
        -source "module Semantics.GroupMasking`n`nlet marker = `"m`"`n"
    New-SemanticsProject -name 'Semantics.GroupCatching' -references @('Semantics.Borrowed', 'Semantics.Borrower') `
        -source "module Semantics.GroupCatching`n`nlet marker = `"c`"`n"

    $alone = Invoke-FableDirect 'Semantics.Borrower'
    $masking = Invoke-FableDirect 'Semantics.GroupMasking'
    $catching = Invoke-FableDirect 'Semantics.GroupCatching'

    # 15. What the per-entry compile buys, stated as the thing that would be lost: a package whose
    # Fable arm has not declared its own dependency fails, which is the question a CONSUMER
    # transpiling that package alone asks.
    Assert 'a Fable arm borrowing an undeclared dependency FAILS when the package is entered alone' `
    (($alone.Exit -ne 0) -and ($alone.Text -match "Semantics\.Borrower.*'Semantics' is not defined")) $alone.Text

    # 16. And why Phase 1621 shipped no grouping. Fable flattens the reference graph into ONE
    # compilation that does NOT enforce boundaries between members, so the SAME member is masked or
    # caught according to flattened source order alone — which tracks the group entry's reference
    # declaration order and which no author controls.
    #
    # The `catching` half is the discriminator, and it is not decoration: without it, `masking`
    # would also pass if the borrow had quietly become legal for some unrelated reason, and the
    # assertion would report a masking that was not happening.
    Assert 'the SAME member is MASKED inside a multi-reference entry that lists it first' `
    ($masking.Exit -eq 0) $masking.Text
    Assert 'and is CAUGHT by the same entry with its members declared the other way round' `
    (($catching.Exit -ne 0) -and ($catching.Text -match "Semantics\.Borrower.*'Semantics' is not defined")) $catching.Text

    # If either of the two above ever flips, Fable's semantics have changed and grouping entries by
    # property signature may have become sound. That is the one thing this file can do for that
    # header section which the section cannot do for itself: make it falsifiable rather than let it
    # age quietly into being wrong.

    # ── 17-20. The client render suite's leg goes red on each planted regression (Phase 2550) ──
    #
    # The suite (`tests/fable-render/`) holds three claims no .NET suite can: a kept node is the
    # identical element under the subtree memo, one `dangerouslySetInnerHTML` object serves every emit
    # of one markup, and a mounted markdown sink re-rendered with unchanged markup is not reparsed. A
    # suite whose claims cannot fail is decoration, so each is broken here in the COMPILED renderer
    # (`drive.mjs --plant`, reached through `FUARAN_FABLE_RENDER_PLANT`) and the STAGE is required to go
    # red, with the render leg as its one failure and the case that caught it named. The unplanted
    # control runs first and must be green, so a red below is the plant and not the harness.
    #
    # Over the REAL tree rather than the scratch one: the subject is the renderer. The control runs the
    # full lane, which records the law harness and the program parity leg green; the planted runs use the
    # fast lane, where those two are skipped by address and the render leg, which consults no record
    # under a plant, is the only thing that runs. Each planted run is a real Fable compile (minutes).

    Write-Host ''
    Write-Host '── the client render suite: go-red proof ──────────────────' -ForegroundColor Cyan

    function Invoke-RenderStage {
        param([string] $lane, [string] $plant = '')
        $previousLane = $env:FUARAN_TEST_LANE
        $previousPlant = $env:FUARAN_FABLE_RENDER_PLANT
        $env:FUARAN_TEST_LANE = $lane
        if ($plant) { $env:FUARAN_FABLE_RENDER_PLANT = $plant } else { Remove-Item Env:FUARAN_FABLE_RENDER_PLANT -ErrorAction SilentlyContinue }
        try {
            # Never piped, for the reason Invoke-Gate gives.
            $output = & pwsh -NoProfile -File $gate -SkipPortability -SkipCoreFable -SkipPackConsumer -SkipWatchConsumer 2>&1
            $exit = $LASTEXITCODE
        }
        finally {
            if ($null -eq $previousLane) { Remove-Item Env:FUARAN_TEST_LANE -ErrorAction SilentlyContinue }
            else { $env:FUARAN_TEST_LANE = $previousLane }
            if ($null -eq $previousPlant) { Remove-Item Env:FUARAN_FABLE_RENDER_PLANT -ErrorAction SilentlyContinue }
            else { $env:FUARAN_FABLE_RENDER_PLANT = $previousPlant }
        }
        [pscustomobject]@{ Exit = $exit; Text = ($output | Out-String) }
    }

    # 17. The control: unplanted, the leg runs every case green and the stage is green.
    $renderControl = Invoke-RenderStage -lane 'full'
    Assert 'the client render suite runs green over the unplanted renderer' `
    (($renderControl.Exit -eq 0) -and ($renderControl.Text -match '(?m)^\s*TOTAL tests=[1-9]\d* failed=0\s*$')) $renderControl.Text

    # 18-20. One plant per claim, each with the case that must catch it.
    $renderPlants = @(
        @{ Plant = 'memo'; Case = 'a kept node under the same context and generation is the identical element' }
        @{ Plant = 'prop'; Case = 'two emits of one markup share the prop object' }
        @{ Plant = 'sink'; Case = 'a re-render with unchanged markup records no childList mutation' }
    )
    foreach ($p in $renderPlants) {
        $planted = Invoke-RenderStage -lane 'fast' -plant $p.Plant
        Assert "plant '$($p.Plant)': the edit was applied to the compiled renderer" `
        ($planted.Text -match "PLANTED '$($p.Plant)' in ") $planted.Text
        Assert "plant '$($p.Plant)': the stage goes red" ($planted.Exit -ne 0) $planted.Text
        Assert "plant '$($p.Plant)': the render leg is the stage's one failure" `
        (($planted.Text -match '==== Fable stage: FAILED \(1\)') -and ($planted.Text -match 'LEG FAILED: the client render suite run under node')) $planted.Text
        Assert "plant '$($p.Plant)': the case that caught it is named" `
        ($planted.Text -match ('(?m)^\s*FAIL .*' + [regex]::Escape($p.Case))) $planted.Text
    }

    # A planted red is about the plant, not the tree: it neither consults nor clears the record the
    # control wrote, so the next unplanted narrow run still stands on it.
    $renderAfter = Invoke-RenderStage -lane 'fast'
    Assert 'a planted run leaves the recorded green of the unplanted tree alone' `
    (($renderAfter.Exit -eq 0) -and ($renderAfter.Text -cmatch 'SKIPPED BY ADDRESS tests/fable-render/FableRender\.fsproj')) $renderAfter.Text

}
finally {
    if (-not $KeepScratch) {
        Remove-Item -Recurse -Force $scratch -ErrorAction SilentlyContinue
        Remove-Item -Recurse -Force $semantics -ErrorAction SilentlyContinue
    }
}

Write-Host ''

if ($failures.Count -gt 0) {
    Write-Host "==== fable-check go-red proof: FAILED ($($failures.Count))" -ForegroundColor Red
    foreach ($f in $failures) { Write-Host "     $f" -ForegroundColor Red }
    exit 1
}

Write-Host '==== fable-check go-red proof: green' -ForegroundColor Green
exit 0
