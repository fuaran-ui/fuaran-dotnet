#Requires -Version 7.0
<#
.SYNOPSIS
  The go-red proof for `run-suites.ps1`: each rule it states, pinned with small stand-in suites. It
  also pins that `run.ps1` writes a redirected log in UTF-8.

.DESCRIPTION
  A stand-in suite is a few lines of PowerShell listed in a roster of its own under the temp folder,
  so nothing is built and no real suite runs. Every case starts the runner as `Build.fs` does, in a
  `pwsh` of its own, and reads what it printed and its exit code.

  It is NOT part of the gate: it proves a property of the runner rather than of the repository. Run it
  when `run-suites.ps1` changes, or how `run.ps1` sets the console's encoding:

      pwsh -NoProfile -File scripts/run-suites.tests.ps1

  EXIT 0 = every assertion held.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$runner = Join-Path $PSScriptRoot 'run-suites.ps1'
$scratch = Join-Path ([IO.Path]::GetTempPath()) "run-suites-tests-$PID"
$failures = [Collections.Generic.List[string]]::new()
$summaryLine = '[10:00:00 INF] EXPECTO! 1,204 tests run in 00:00:01.5 for a name - with dashes – 1,200 passed, 4 ignored, 0 failed, 0 errored. Success!'

function Assert {
    param([string] $what, [bool] $held, [string] $detail = '')
    if ($held) { Write-Host "  ok   $what" -ForegroundColor Green }
    else {
        Write-Host "  FAIL $what" -ForegroundColor Red
        if ($detail) { Write-Host $detail -ForegroundColor DarkGray }
        $failures.Add($what)
    }
}

function New-Roster {
    # `$suites` is an ordered map: name -> @{ Body = <script>; <roster member> = <value>; ... }.
    # A stand-in's `mark` writes one line to a file the test reads: `<name> <word> <UTC ticks>`.
    param([System.Collections.Specialized.OrderedDictionary] $suites)
    Remove-Item -Recurse -Force $scratch -ErrorAction SilentlyContinue
    [void] (New-Item -ItemType Directory -Force -Path $scratch)
    $entries = foreach ($name in $suites.Keys) {
        $prologue = "function mark(`$word) { [IO.File]::WriteAllText(`"`$PSScriptRoot/$name.`$word.mark`", [DateTime]::UtcNow.Ticks) }"
        Set-Content -Path (Join-Path $scratch "$name.ps1") -Value "$prologue`nmark start`n$($suites[$name].Body)" -Encoding utf8NoBOM
        $entry = [ordered]@{ project = "$name.ps1" }
        foreach ($member in ($suites[$name].Keys | Where-Object { $_ -ne 'Body' })) { $entry[$member] = $suites[$name][$member] }
        $entry
    }
    @{ suites = @($entries) } | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $scratch 'roster.json') -Encoding utf8NoBOM
    return (@($suites.Keys | ForEach-Object { "$_.ps1" }) -join ';')
}

function Get-Mark {
    param([string] $name, [string] $word)
    [long] (Get-Content -Raw (Join-Path $scratch "$name.$word.mark"))
}

function Get-RunnerArguments {
    param([string] $list, [string[]] $extra, [string] $script = $runner)
    @('-NoProfile', '-File', $script, '-Suites', $list, '-Roster', (Join-Path $scratch 'roster.json')) + $extra
}

$standIn = 'pwsh;-NoProfile;-File;{suite}'

function Invoke-Runner {
    param([string] $list, [string] $degree = '3', [string[]] $extra = @('-Launch', $standIn))
    $previous = $env:FUARAN_SUITE_PARALLELISM
    $env:FUARAN_SUITE_PARALLELISM = $degree
    try { $output = & pwsh @(Get-RunnerArguments $list $extra) 2>&1; $exit = $LASTEXITCODE }
    finally { $env:FUARAN_SUITE_PARALLELISM = $previous }
    [pscustomobject]@{ Exit = $exit; Lines = @($output | ForEach-Object { [string] $_ }); Text = ($output | Out-String) }
}

function Start-Runner {
    # The runner left running, its output going to a file.
    param([string] $list, [string] $degree, [string] $script = $runner)
    $previous = $env:FUARAN_SUITE_PARALLELISM
    $env:FUARAN_SUITE_PARALLELISM = $degree
    try {
        Start-Process pwsh -ArgumentList (Get-RunnerArguments $list @('-Launch', $standIn) $script) -PassThru -NoNewWindow `
            -RedirectStandardOutput (Join-Path $scratch 'live.out') -RedirectStandardError (Join-Path $scratch 'live.err')
    }
    finally { $env:FUARAN_SUITE_PARALLELISM = $previous }
}

function Wait-Until {
    param([scriptblock] $condition, [int] $seconds = 30)
    $deadline = [DateTime]::Now.AddSeconds($seconds)
    while ([DateTime]::Now -lt $deadline) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 100 }
    return $false
}

function Read-Live {
    $file = [IO.File]::Open((Join-Path $scratch 'live.out'), 'Open', 'Read', 'ReadWrite')
    try { [IO.StreamReader]::new($file).ReadToEnd() } finally { $file.Dispose() }
}

function Get-Headings {
    param($run)
    @($run.Lines | Where-Object { $_ -match '^── Expecto: (\S+)\.ps1' } | ForEach-Object { $_ -replace '^── Expecto: (\S+)\.ps1.*', '$1' }) -join ','
}

# The runner writes UTF-8, so that is how Invoke-Runner must read it.
$console = [Console]::OutputEncoding
try { [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false) } catch { }

try {
    Write-Host '── Side by side ──' -ForegroundColor Cyan
    $list = New-Roster ([ordered]@{
            a = @{ Body = "'a one'; Start-Sleep -Milliseconds 300; 'a two'; mark end; '$summaryLine'" }
            b = @{ Body = "`"temp=`$([IO.Path]::GetTempPath())`"; `"env=`$env:TEMP`"; mark end"; seconds = 5 }
            c = @{ Body = "`"temp=`$([IO.Path]::GetTempPath())`"; Start-Sleep 2; mark end"; seconds = 50 }
            d = @{ Body = "Start-Sleep 4; '12 passed, 0 failed'; mark end"; seconds = 20; gateLeg = $true }
            e = @{ Body = "'e'; Start-Sleep 1; mark end"; seconds = 90; alone = 'a stand-in that must run alone' }
            f = @{ Body = "'no counts here'; Start-Sleep 1; mark end"; gateLeg = $true }
        })
    $run = Invoke-Runner $list -degree '2'
    Assert 'a green list exits 0' ($run.Exit -eq 0) $run.Text
    Assert 'the output is printed in roster order' ((Get-Headings $run) -eq 'a,b,c,d,e,f') (Get-Headings $run)
    Assert 'a line is printed as each suite finishes' (@($run.Lines | Where-Object { $_ -match '^\[\d/6\] finished [a-f] \(exit 0, ' }).Count -eq 6) $run.Text
    Assert 'c, the longest that may share, starts first, then d, then b' `
        ((Get-Mark c start) -lt (Get-Mark b start) -and (Get-Mark d start) -lt (Get-Mark b start) -and (Get-Mark b start) -lt (Get-Mark a start))
    Assert 'two run at once' ((Get-Mark d start) -lt (Get-Mark c end)) $run.Text
    Assert 'never more than the degree: b waits for c or d' ((Get-Mark b start) -gt [Math]::Min((Get-Mark c end), (Get-Mark d end)))
    Assert '`alone` runs after the others, although it is the longest' `
        (@('a', 'b', 'c', 'd', 'f' | Where-Object { (Get-Mark $_ end) -gt (Get-Mark e start) }).Count -eq 0)
    $first = [array]::IndexOf($run.Lines, 'a one')
    Assert 'a suite''s output is whole: nothing between its lines' ($first -ge 0 -and $run.Lines[$first + 1] -eq 'a two') $run.Text
    Assert 'a suite''s counts are attributed to it' `
        ($run.Text -match '---- suite: a exit=0 [\d.]+s tests=1,204 passed=1,200 ignored=4 failed=0 errored=0') $run.Text
    Assert 'a gateLeg suite gets its line, with the counts it printed' ($run.Lines -ccontains 'GATE-LEG d.ps1 passed=12 failed=0') $run.Text
    Assert 'a gateLeg suite that prints no counts is one passed leg' ($run.Lines -ccontains 'GATE-LEG f.ps1 passed=1 failed=0') $run.Text
    Assert 'no other suite gets a GATE-LEG line' (@($run.Lines -match '^GATE-LEG').Count -eq 2) $run.Text
    $temps = @($run.Lines -match '^temp=')
    Assert 'each suite has a temp folder of its own' ($temps.Count -eq 2 -and $temps[0] -ne $temps[1]) ($temps -join ' ')
    Assert 'and it is gone afterwards' (-not (Test-Path ($temps[0] -replace '^temp=')))

    Write-Host '── Red ──' -ForegroundColor Cyan
    $list = New-Roster ([ordered]@{
            ok     = @{ Body = "'fine'" }
            slow   = @{ Body = "Start-Sleep 1; 'broken late'; exit 7"; gateLeg = $true }
            quick  = @{ Body = "'broken at once'; exit 3" }
            silent = @{ Body = '' }
            last   = @{ Body = "'still ran'" }
        })
    $run = Invoke-Runner $list -degree '5'
    Assert 'the exit code is the first red suite''s in roster order, not the first to finish' ($run.Exit -eq 7) $run.Text
    Assert 'the failed step is named once, in the text the log''s readers know' `
        (@($run.Lines -cmatch 'verify FAILED at').Count -eq 1 -and $run.Lines -ccontains '== verify FAILED at: slow.ps1') $run.Text
    Assert 'every red suite is named with its exit code' `
        ($run.Lines -ccontains 'slow.ps1 failed (exit 7)' -and $run.Lines -ccontains 'quick.ps1 failed (exit 3)') $run.Text
    Assert 'a suite that prints nothing is red' ($run.Text -match 'silent\.ps1 failed \(exit 0, but it printed nothing') $run.Text
    Assert 'a red gateLeg suite is a failed leg' ($run.Lines -ccontains 'GATE-LEG slow.ps1 passed=0 failed=1') $run.Text
    Assert 'the others still run' ($run.Lines -contains 'still ran') $run.Text
    $run = Invoke-Runner 'silent.ps1' -degree '2'
    Assert 'a silent suite is red on its own account' ($run.Exit -eq 1 -and $run.Lines -ccontains '== verify FAILED at: silent.ps1') $run.Text
    $run = Invoke-Runner 'ok.ps1;last.ps1' -extra @('-Launch', 'fuaran-no-such-command;{suite}')
    Assert 'a suite that cannot start is red' ($run.Exit -eq 1 -and $run.Text -match 'ok\.ps1 failed \(it did not start: ') $run.Text

    Write-Host '── One at a time ──' -ForegroundColor Cyan
    $list = New-Roster ([ordered]@{
            one   = @{ Body = "'one'; mark end"; alone = 'first in the roster, so first here' }
            two   = @{ Body = "'two'; mark end" }
            three = @{ Body = "'three'; exit 4"; seconds = 99 }
            four  = @{ Body = "'four'" }
        })
    $run = Invoke-Runner $list -degree '1'
    Assert 'degree 1 runs in roster order, whatever `seconds` and `alone` say' `
        ((Get-Mark one end) -lt (Get-Mark two start) -and (Get-Mark two end) -lt (Get-Mark three start)) $run.Text
    Assert 'and stops at the first red suite' `
        ($run.Exit -eq 4 -and -not (Test-Path (Join-Path $scratch 'four.start.mark')) -and $run.Lines -ccontains '== verify FAILED at: three.ps1') $run.Text
    $run = Invoke-Runner 'one.ps1;two.ps1' -degree '3' -extra @('-Launch', $standIn, '-Build')
    Assert '-Build runs one at a time whatever the degree' ($run.Exit -eq 0 -and $run.Text -match 'Suites: 2, 1 at a time \(each builds') $run.Text

    $list = New-Roster ([ordered]@{ live = @{ Body = "'before'; while (-not (Test-Path `"`$PSScriptRoot/go`")) { Start-Sleep -Milliseconds 50 }; 'after'" } })
    $process = Start-Runner $list '1'
    $seen = Wait-Until { (Test-Path (Join-Path $scratch 'live.out')) -and (Read-Live) -match 'before' }
    Assert 'degree 1 prints a suite''s output while the suite is still running' ($seen -and -not $process.HasExited)
    Set-Content (Join-Path $scratch 'go') ''
    Assert 'and the runner then ends' ($process.WaitForExit(30000))

    Write-Host '── Characters outside ASCII ──' -ForegroundColor Cyan
    # The file's bytes are read, because reading it as text would go through an encoding of its own. The
    # console starts in a code page that holds neither character, as a Windows console does by default.
    $list = New-Roster ([ordered]@{ wide = @{ Body = "`"wide=`$([char]0x2013)`$([char]0x2605)=`"" } })
    $caller = Join-Path $scratch 'caller.ps1'
    Set-Content -Path $caller -Value "Write-Host 'printed first'`
& '$runner' @args" -Encoding utf8NoBOM
    $utf8 = [Console]::OutputEncoding
    foreach ($degree in '1', '2') {
        foreach ($script in $runner, $caller) {
            try {
                try { [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(437) } catch { Write-Host '  note no console, so no code page to set' }
                $process = Start-Runner "$list;$list" $degree $script
                $ended = $process.WaitForExit(30000)
            }
            finally { try { [Console]::OutputEncoding = $utf8 } catch { } }
            $hex = [Convert]::ToHexString([IO.File]::ReadAllBytes((Join-Path $scratch 'live.out')))
            $from = if ($script -eq $caller) { 'called from a script that has printed' } else { 'started on its own' }
            $lines = [regex]::Matches($hex, '776964653D(.*?)3D') # wide=...=
            Assert "degree $degree, ${from}: a suite's characters reach a redirected log as UTF-8" `
                ($ended -and $lines.Count -eq 2 -and @($lines | Where-Object { $_.Groups[1].Value -ne 'E28093E29885' }).Count -eq 0) `
                "       bytes: $($lines | ForEach-Object { $_.Groups[1].Value })"
            Assert "degree $degree, ${from}: and so does its heading" ($hex.Contains('E29480E29480204578706563746F3A20776964652E707331'))
        }
    }

    # The gate script, with every stage it can skip skipped: it restores the tools, prints one heading and
    # its verdict, and ends. The refusal is written by Write-Error, so it is the error stream's case.
    $gate = Join-Path $PSScriptRoot '../run.ps1'
    $star = [string] [char]0x2605
    $skips = 'Format', 'Build', 'Tests', 'Fable', 'ValidatorCoverage', 'CodesCheck', 'ContentJs', 'DriftChecks', 'PublishCheck' | ForEach-Object { "-Skip$_" }
    $cases = @(
        @{ What = 'run.ps1: its heading and its verdict'; Script = $gate; Arguments = $skips; Exit = 0; Stream = 'out'
            Expected = "$([char]0x2500)$([char]0x2500) dotnet tool restore ", "$([char]0x2713) Verify passed." }
        @{ What = 'run.ps1: an error'; Script = $gate; Arguments = '-Lane', 'selected', '-Manifest', "absent-$star.json"; Exit = 1; Stream = 'err'
            Expected = , "absent-$star.json" }
        @{ What = 'the runner: a refused list'; Script = $runner; Arguments = '-Suites', "absent-$star", '-Roster', (Join-Path $scratch 'roster.json'); Exit = 1; Stream = 'out'
            Expected = , "absent-$star." }
    )
    foreach ($case in $cases) {
        # The caller notes the code page it is left with, in a file, so that the log is the script's own.
        $quoted = @($case.Arguments | ForEach-Object { if ($_ -like '-*') { $_ } else { "'$_'" } }) -join ' '
        Set-Content -Path $caller -Encoding utf8NoBOM -Value @"
`$before = [Console]::OutputEncoding.CodePage
try { & '$($case.Script)' $quoted } finally { Set-Content '$scratch/left' "`$before `$([Console]::OutputEncoding.CodePage)" }
exit `$LASTEXITCODE
"@
        try {
            try { [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(437) } catch { }
            $process = Start-Process pwsh -ArgumentList '-NoProfile', '-File', $caller -PassThru -NoNewWindow `
                -RedirectStandardOutput (Join-Path $scratch 'live.out') -RedirectStandardError (Join-Path $scratch 'live.err')
            $ended = $process.WaitForExit(120000)
        }
        finally { try { [Console]::OutputEncoding = $utf8 } catch { } }
        $bytes = [IO.File]::ReadAllBytes((Join-Path $scratch "live.$($case.Stream)"))
        $text = try { [Text.UTF8Encoding]::new($false, $true).GetString($bytes) } catch { '' }
        Assert "$($case.What) reaches a redirected log as UTF-8, with nothing in it that is not" `
            ($ended -and $process.ExitCode -eq $case.Exit -and @($case.Expected | Where-Object { -not $text.Contains($_) }).Count -eq 0) `
            "       exit $($process.ExitCode), bytes: $([Convert]::ToHexString($bytes, 0, [Math]::Min(80, $bytes.Length)))"
        $left = -split (Get-Content (Join-Path $scratch 'left'))
        Assert "$($case.What): the caller's own encoding is put back" ($left[0] -eq $left[1]) "       $left"
    }

    Write-Host '── The degree ──' -ForegroundColor Cyan
    $list = New-Roster ([ordered]@{ a = @{ Body = "'a'" }; b = @{ Body = "'b'" }; c = @{ Body = "'c'" }; d = @{ Body = "'d'" }; e = @{ Body = "'e'" }; f = @{ Body = "'f'" }; g = @{ Body = "'g'" } })
    $expected = [Math]::Max(1, [Math]::Min(6, [Math]::Floor([Environment]::ProcessorCount / 2)))
    foreach ($value in '', 'many', '0', '-2') {
        Assert "FUARAN_SUITE_PARALLELISM='$value' gives the default" ((Invoke-Runner $list -degree $value).Text -match "Suites: 7, $expected at a time")
    }

    Write-Host '── The list ──' -ForegroundColor Cyan
    $run = Invoke-Runner 'a.ps1;typo.ps1'
    Assert 'a suite the roster does not list is refused before anything runs' ($run.Exit -ne 0 -and $run.Text -match 'does not list typo\.ps1' -and $run.Text -notmatch 'finished') $run.Text
    $run = Invoke-Runner ''
    Assert 'an empty list says so' ($run.Exit -eq 0 -and $run.Text -match 'No suite to run') $run.Text
    foreach ($alone in '', $true) {
        $list = New-Roster ([ordered]@{ a = @{ Body = "'a'"; alone = $alone } })
        $run = Invoke-Runner $list
        Assert "``alone``: '$alone' is refused, because the value is the reason" ($run.Exit -ne 0 -and $run.Text -match 'without a reason') $run.Text
    }

    Write-Host '── The runner stopped ──' -ForegroundColor Cyan
    # Windows only: elsewhere a killed runner has nothing left that could stop its suites (D100).
    if ($IsWindows) {
        $body = "Set-Content `"`$PSScriptRoot/{0}.pid`" `$PID; Start-Sleep 120"
        $list = New-Roster ([ordered]@{ a = @{ Body = $body -f 'a' }; b = @{ Body = $body -f 'b' } })
        $process = Start-Runner $list '2'
        $up = Wait-Until { (Test-Path (Join-Path $scratch 'a.pid')) -and (Test-Path (Join-Path $scratch 'b.pid')) }
        $pids = @('a', 'b' | ForEach-Object { [int] (Get-Content (Join-Path $scratch "$_.pid")) })
        Assert 'both stand-ins are running' ($up -and @(Get-Process -Id $pids -ErrorAction SilentlyContinue).Count -eq 2)
        $process.Kill($false)
        Assert 'killing the runner ends the suites it started' `
            (Wait-Until { @(Get-Process -Id $pids -ErrorAction SilentlyContinue).Count -eq 0 } 10)
    }
    else { Write-Host '  skip killing the runner (Windows only)' -ForegroundColor Yellow }
}
finally {
    try { [Console]::OutputEncoding = $console } catch { }
    Remove-Item -Recurse -Force $scratch -ErrorAction SilentlyContinue
}

Write-Host ''
if ($failures.Count -gt 0) {
    Write-Host "$($failures.Count) assertion(s) FAILED." -ForegroundColor Red
    exit 1
}
Write-Host 'Every assertion held.' -ForegroundColor Green
exit 0
