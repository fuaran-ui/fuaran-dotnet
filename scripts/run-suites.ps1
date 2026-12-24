#Requires -Version 7.0
<#
.SYNOPSIS
  Runs a given list of test suites several at a time, and reports them in roster order.

.DESCRIPTION
  The one suite runner of this repository. `run.ps1` and `Build.fs`'s `Test` target each choose
  WHICH suites run (the lane, the manifest, the corpus gate) and hand the list here, so the two entry
  points cannot come to run suites in different ways. The decision record is docs/DECISIONS.md, D100.

  - At most N suites run at once, the longest first by the roster's `seconds`. N is half the logical
    cores, no more than $MaxDegree, unless FUARAN_SUITE_PARALLELISM names another.
  - Each suite has a temp folder of its own, removed at the end.
  - A line is printed as each suite finishes. A suite's own output is held and printed whole, in
    roster order, whatever order the suites finished in.
  - A suite the roster marks `alone` runs after the others, with nothing beside it.
  - Every suite in the list runs, and every red one is named. The exit code is that of the first red
    suite in roster order. A suite that does not start, or exits 0 having printed nothing, is red.
  - N = 1 is the plain sequential run: roster order, output as it is written, stopping at the first
    red suite. -Build forces it, because a suite that builds may write an output folder another suite
    is running from.
  - A runner that is interrupted stops the suites it started. On Windows that holds when the runner
    is killed too.

  `scripts/run-suites.tests.ps1` pins these rules. It is not part of the gate.
#>
[CmdletBinding()]
param(
    # Roster `project` paths, in roster order: an array, or one string separated by `;` (what
    # `pwsh -File` can carry).
    [Parameter(Mandatory)] [AllowEmptyCollection()] [AllowEmptyString()] [string[]] $Suites,
    [string] $Configuration = 'Release',
    # Build each suite as it is run, instead of running what is already built.
    [switch] $Build,
    [string] $Roster = (Join-Path $PSScriptRoot '../test-suites.json'),
    # The command that runs one suite, `{suite}` standing for its path, separated by `;`. The tests
    # give their stand-in suites one of their own.
    [string] $Launch = ''
)

$ErrorActionPreference = 'Stop'

# The suites write UTF-8 to a redirected stream only when the console they share says so, and so does
# this script. PowerShell's host keeps the encoding it finds at its first write, so this comes before
# anything is printed. With no console there is nothing to set and UTF-8 is already the default. The
# `finally` that puts the caller's encoding back is at the end of the file, and what lies between is not
# indented for it.
$encoding = [Console]::OutputEncoding
try { [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false) } catch { $encoding = $null }
try {

$MaxDegree = 6

function Get-SuiteDegree {
    # An unreadable override falls back to the default: the safe direction is to run the suites.
    $requested = 0
    if ([int]::TryParse("$env:FUARAN_SUITE_PARALLELISM".Trim(), [ref] $requested) -and $requested -ge 1) { return $requested }
    return [Math]::Max(1, [Math]::Min($MaxDegree, [Environment]::ProcessorCount -shr 1))
}

# What PowerShell cannot do itself: collect two output streams from background threads in the order
# they arrive, and tie the suites' lifetime to this process's. A Windows job object marked
# kill-on-close ends every process in it when its last handle closes, which a killed runner's does.
if (-not ('Fuaran.SuiteOutput' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Fuaran
{
    public sealed class SuiteOutput
    {
        public readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();
        private int open = 2;

        public bool Closed { get { return Volatile.Read(ref open) <= 0; } }

        public void Attach(Process p)
        {
            DataReceivedEventHandler take = (s, e) =>
            {
                if (e.Data == null) Interlocked.Decrement(ref open); else Lines.Enqueue(e.Data);
            };
            p.OutputDataReceived += take;
            p.ErrorDataReceived += take;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
    }

    public sealed class SuiteJob : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Limits
        {
            public long PerProcessTime, PerJobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint Priority, Scheduling;
            public ulong Io0, Io1, Io2, Io3, Io4, Io5;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr security, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        private IntPtr job;

        public SuiteJob()
        {
            if (!OperatingSystem.IsWindows()) return;
            job = CreateJobObjectW(IntPtr.Zero, null);
            var limits = new Limits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (job == IntPtr.Zero || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<Limits>()))
                throw new System.ComponentModel.Win32Exception();
        }

        // A process that has already ended cannot be assigned, and does not need to be.
        public void Add(Process p)
        {
            if (job != IntPtr.Zero && !AssignProcessToJobObject(job, p.Handle) && !p.HasExited)
                throw new System.ComponentModel.Win32Exception();
        }

        public void Dispose()
        {
            if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
        }
    }
}
'@
}

$ansi = [regex] '\x1B\[[0-9;?]*[A-Za-z]'

# Expecto's summary line. The counts are thousands-formatted (`1,520 tests run`), the separator before
# them is an en dash, and the test list's name is free text that may hold spaces and dashes of its own.
$expectoSummary = [regex] '([\d,]+) tests run in \S+ for .+? ([\d,]+) passed, ([\d,]+) ignored, ([\d,]+) failed, ([\d,]+) errored'

function Write-SuiteText {
    # For a suite's own text, which may hold characters outside ASCII. A caller in this process that has
    # already printed has fixed the encoding Write-Host uses (see the top of this script), so in a
    # redirected log Write-Host would replace what that code page lacks. [Console]::Out follows the setting.
    param([string] $text, [hashtable] $style = @{})
    if ([Console]::IsOutputRedirected) { [Console]::Out.WriteLine($text) }
    else { Write-Host $text @style }
}

function Write-SuiteHeading {
    param($suite)
    Write-Host ''
    Write-SuiteText "── Expecto: $($suite.Project) ──────────────────────────────────────────────" @{ ForegroundColor = 'Cyan' }
}

function Write-SuiteOutput {
    param($suite)
    $line = $null
    while ($suite.Output.Lines.TryDequeue([ref] $line)) {
        $suite.Text.Add($ansi.Replace($line, ''))
        Write-SuiteText $line
    }
}

function Write-SuiteVerdict {
    # Everything that follows a suite's output: its GATE-LEG line, why it is red, and its counts.
    param($suite)
    $text = $suite.Text -join "`n"

    if (-not $suite.Red -and [string]::IsNullOrWhiteSpace($text)) {
        $suite.Red = $true
        $suite.Why = 'exit 0, but it printed nothing, so nothing says a test ran'
    }

    if ($suite.GateLeg) {
        $passed, $failed =
            if ($text -match '(\d+)\s+passed,\s*(\d+)\s+failed') { $Matches[1], $Matches[2] }
            elseif ($suite.Red) { 0, 1 }
            else { 1, 0 }
        Write-Host "GATE-LEG $($suite.Project) passed=$passed failed=$failed"
    }

    $summary = $expectoSummary.Match($text)
    $counts =
        if ($summary.Success) {
            $n = $summary.Groups
            "tests=$($n[1]) passed=$($n[2]) ignored=$($n[3]) failed=$($n[4]) errored=$($n[5])"
        }
        else { 'no Expecto summary (not an Expecto console, or it did not reach its summary)' }
    Write-Host ('---- suite: {0} exit={1} {2:F1}s {3}' -f $suite.Label, $suite.Exit, $suite.Seconds, $counts)
}

function Start-Suite {
    param($suite)
    $suite.Started = $true
    $suite.Clock = [Diagnostics.Stopwatch]::StartNew()

    $temp = Join-Path $tempRoot ('{0:D2}' -f $suite.Index)
    [void] (New-Item -ItemType Directory -Force -Path $temp)

    $command = @($launchCommand | ForEach-Object { $_.Replace('{suite}', $suite.Project) })
    $start = [Diagnostics.ProcessStartInfo]::new($command[0])
    foreach ($argument in ($command | Select-Object -Skip 1)) { $start.ArgumentList.Add($argument) }
    $start.WorkingDirectory = $workingDirectory
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $start.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)
    foreach ($name in 'TEMP', 'TMP', 'TMPDIR') { $start.Environment[$name] = $temp }

    try {
        $suite.Process = [Diagnostics.Process]::Start($start)
        $job.Add($suite.Process)
        $suite.Output.Attach($suite.Process)
    }
    catch {
        if ($suite.Process) { $suite.Process.Kill($true); throw }
        $suite.Finished = $true
        $suite.Red = $true
        $suite.Exit = 1
        $suite.Why = "it did not start: $($_.Exception.GetBaseException().Message)"
    }
}

function Test-SuiteEnded {
    # Ended means the process has exited AND its output is closed, so no line is lost. A process the
    # suite left behind can hold the output open for ever, hence the bound on the second half.
    param($suite)
    if (-not $suite.Process.HasExited) { return $false }
    if (-not $suite.Output.Closed -and ([DateTime]::Now - $suite.Process.ExitTime).TotalSeconds -lt 5) { return $false }
    $suite.Exit = $suite.Process.ExitCode
    $suite.Red = $suite.Exit -ne 0
    if ($suite.Red) { $suite.Why = "exit $($suite.Exit)" }
    return $true
}

# ── The list, checked against the roster ────────────────────────────────────

function Deny-List {
    param([string] $reason)
    Write-Host "$rosterPath $reason" -ForegroundColor Red
    exit 1
}

$rosterPath = (Resolve-Path $Roster).Path
$workingDirectory = Split-Path -Parent $rosterPath
$entries = @{}
foreach ($entry in (Get-Content -Raw -Path $rosterPath | ConvertFrom-Json).suites) {
    if ($entry.PSObject.Properties['alone'] -and ($entry.alone -isnot [string] -or [string]::IsNullOrWhiteSpace($entry.alone))) {
        Deny-List "marks $($entry.project) ``alone`` without a reason. The value of ``alone`` is the reason."
    }
    $entries[$entry.project] = $entry
}

$names = @($Suites -split ';' | ForEach-Object { $_.Trim().Replace('\', '/') } | Where-Object { $_ })
if ($names.Count -eq 0) {
    # Reached when every chosen suite was skipped by name. Whether that is allowed is the caller's rule.
    Write-Host 'No suite to run.'
    exit 0
}

$index = 0
$list = @(foreach ($name in $names) {
        $entry = $entries[$name]
        if (-not $entry) { Deny-List "does not list $name." }
        [pscustomobject]@{
            Index = ++$index; Project = $name; Label = [IO.Path]::GetFileNameWithoutExtension($name)
            Weight = [double] $entry.seconds; Alone = [bool] $entry.alone; GateLeg = [bool] $entry.gateLeg
            Process = $null; Output = [Fuaran.SuiteOutput]::new(); Text = [Collections.Generic.List[string]]::new()
            Clock = $null; Seconds = 0.0; Started = $false; Finished = $false; Printed = $false
            Red = $false; Exit = $null; Why = ''
        }
    })

$launchCommand =
    if ($Launch) { $Launch -split ';' }
    elseif ($Build) { 'dotnet', 'run', '--project', '{suite}', '-c', $Configuration }
    # `--no-build` MUST precede `--project`, or `dotnet run` forwards it to the suite. And it is
    # `dotnet run`, never `dotnet test`, which does nothing on an Expecto console and says so nowhere.
    else { 'dotnet', 'run', '--no-build', '--project', '{suite}', '-c', $Configuration }

$degree = if ($Build) { 1 } else { [Math]::Min($list.Count, (Get-SuiteDegree)) }
$sequential = $degree -eq 1

# Starting order. Sort-Object is stable here, so suites of one weight keep roster order.
$queue = [Collections.Generic.Queue[object]]::new()
$ordered = if ($sequential) { $list } else { $list | Sort-Object -Stable Alone, @{ Expression = 'Weight'; Descending = $true } }
foreach ($suite in $ordered) { $queue.Enqueue($suite) }

Write-Host ''
Write-Host "Suites: $($list.Count), $degree at a time$(if ($Build) { ' (each builds as it runs)' })."

# ── The run ─────────────────────────────────────────────────────────────────

$tempRoot = Join-Path ([IO.Path]::GetTempPath()) "fuaran-suites-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$job = [Fuaran.SuiteJob]::new()
$running = [Collections.Generic.List[object]]::new()
$clock = [Diagnostics.Stopwatch]::StartNew()
$finished = 0

try {
    while ($queue.Count -gt 0 -or $running.Count -gt 0) {
        while ($queue.Count -gt 0 -and $running.Count -lt $degree) {
            if (-not $sequential -and $running.Count -gt 0 -and ($queue.Peek().Alone -or $running[0].Alone)) { break }
            $next = $queue.Dequeue()
            if ($sequential) { Write-SuiteHeading $next }
            Start-Suite $next
            $running.Add($next)
        }

        foreach ($suite in @($running)) {
            if ($sequential) { Write-SuiteOutput $suite }
            if (-not $suite.Finished -and -not (Test-SuiteEnded $suite)) { continue }
            $suite.Finished = $true
            $suite.Seconds = $suite.Clock.Elapsed.TotalSeconds
            [void] $running.Remove($suite)
            $finished++
            if (-not $sequential) {
                $how = if ($null -eq $suite.Process) { 'did not start' } else { "exit $($suite.Exit)" }
                Write-Host ('[{0}/{1}] finished {2} ({3}, {4:F1}s)' -f $finished, $list.Count, $suite.Label, $how, $suite.Seconds)
            }
        }

        foreach ($suite in $list) {
            if ($suite.Printed) { continue }
            if (-not $suite.Finished) { break }
            if (-not $sequential) { Write-SuiteHeading $suite }
            Write-SuiteOutput $suite
            Write-SuiteVerdict $suite
            $suite.Printed = $true
            if ($sequential -and $suite.Red) { $queue.Clear() }
        }

        if ($running.Count -gt 0) { Start-Sleep -Milliseconds 50 }
    }
}
finally {
    # Ctrl+C and an error in this script both come through here. Closing the job covers the rest.
    foreach ($suite in $running) {
        if ($suite.Process) { try { $suite.Process.Kill($true) } catch { } }
    }
    $job.Dispose()
    Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue
}

$red = @($list | Where-Object Red)
$sum = ($list | Measure-Object -Property Seconds -Sum).Sum
Write-Host ''
Write-Host ('Suites: {0} of {1} ran in {2:F1}s, {3} at a time (their own times add up to {4:F1}s).' -f $finished, $list.Count, $clock.Elapsed.TotalSeconds, $degree, $sum)

if ($red.Count -gt 0) {
    foreach ($suite in $red) { Write-Host "$($suite.Project) failed ($($suite.Why))" -ForegroundColor Red }
    Write-Host "== verify FAILED at: $($red[0].Project)" -ForegroundColor Red
    exit $(if ($red[0].Exit) { $red[0].Exit } else { 1 })
}
exit 0

}
finally {
    if ($encoding) { [Console]::OutputEncoding = $encoding }
}
