<#
.SYNOPSIS
  The apply parity leg (Phase 2683): the apply engine compiled by Fable replays every op of the
  committed golden and must produce its bytes.

.DESCRIPTION
  `src/Fuaran.UI.Ops.Tests/apply-parity.golden.json` is the oracle the .NET suite
  (`ApplyParityTests.fs`) asserts every corpus op's apply outcome against, and it embeds each op's
  bytes. This leg Fable-compiles `samples/apply-demo` (whose `ApplyParity.evalOp` is the same pure
  module the .NET suite runs), then runs `samples/apply-demo/parity-runner.mjs` under Node, which
  replays each golden op and byte-compares the result, and checks the transpiled SHA-256 against
  its vectors.

  ONE entry point, two callers: the Fable stage (`fable-check.ps1`, section 2c') and CI's
  `fable-parity` job both run this script, so the two cannot run different legs. It provisions
  what it needs itself (the repo's .NET tools, a fresh output directory) and needs no npm install
  and no corpus checkout. Without Node it FAILS: a leg that skipped would read as green.

.PARAMETER OutDir
  Where the Fable output goes. Default `samples/apply-demo/output` (gitignored). It is removed
  before the compile and, unless -KeepOutput, after the run.

.PARAMETER Golden
  The golden to replay. Default the committed one; a perturbed copy is how the leg's go-red proof
  is run (`-Golden <copy>` must fail).

.PARAMETER SkipCompile
  Reuse the Fable output already in -OutDir (for repeating the Node run against another golden).

.PARAMETER KeepOutput
  Leave -OutDir in place after the run.

.PARAMETER NoRestore
  Restore neither the .NET tools nor the project: the caller has done both. The Fable stage passes
  it, because a restore rewrites the `obj/` files its other compiles are reading.
#>
param(
    [string] $OutDir,
    [string] $Golden,
    [switch] $SkipCompile,
    [switch] $KeepOutput,
    [switch] $NoRestore
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..' '..')).Path
$demoDir = Join-Path $repoRoot 'samples' 'apply-demo'
$project = Join-Path $demoDir 'ApplyDemo.fsproj'
$runner = Join-Path $demoDir 'parity-runner.mjs'

if (-not $OutDir) { $OutDir = Join-Path $demoDir 'output' }
if (-not $Golden) { $Golden = Join-Path $repoRoot 'src' 'Fuaran.UI.Ops.Tests' 'apply-parity.golden.json' }

if (-not (Test-Path -LiteralPath $Golden -PathType Leaf)) {
    Write-Host "apply parity: the golden is absent at $Golden" -ForegroundColor Red
    exit 1
}

if (-not (Get-Command node -CommandType Application -ErrorAction SilentlyContinue)) {
    Write-Host 'apply parity: no `node` on PATH; the leg runs the Fable output under Node and cannot pass without it' -ForegroundColor Red
    exit 1
}

if (-not $SkipCompile) {
    if (-not $NoRestore) {
        $global:LASTEXITCODE = 0
        & dotnet tool restore | Out-Host

        if ($LASTEXITCODE -ne 0) {
            Write-Host "apply parity: dotnet tool restore failed (exit $LASTEXITCODE)" -ForegroundColor Red
            exit 1
        }
    }

    Remove-Item -Recurse -Force -LiteralPath $OutDir -ErrorAction SilentlyContinue

    # --noCache: a stale Fable cache must not stand in for the compile under test. The call is not
    # piped, so its own exit status is the one read.
    $fableArguments = @('fable', $project, '-o', $OutDir, '--noCache') + $(if ($NoRestore) { '--noRestore' })
    $global:LASTEXITCODE = 0
    & dotnet @fableArguments

    if ($LASTEXITCODE -ne 0) {
        Write-Host "apply parity: the Fable compile of $project failed (exit $LASTEXITCODE)" -ForegroundColor Red
        exit 1
    }
}

$global:LASTEXITCODE = 0
& node $runner $OutDir $Golden
$nodeExit = $LASTEXITCODE

if (-not $KeepOutput -and -not $SkipCompile) {
    Remove-Item -Recurse -Force -LiteralPath $OutDir -ErrorAction SilentlyContinue
}

if ($nodeExit -ne 0) {
    Write-Host "apply parity: FAILED (node exit $nodeExit)" -ForegroundColor Red
    exit 1
}

Write-Host 'apply parity: PASS' -ForegroundColor Green
exit 0
