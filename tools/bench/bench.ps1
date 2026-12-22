<#
.SYNOPSIS
  Measures the RAM that NORYVI and other browsers use on the same pages.

.DESCRIPTION
  For each configuration and page, the script starts the browser with a fresh, throwaway profile,
  waits until the page has loaded, lets it settle, and then takes three samples of the total
  private working set of the whole process tree. Private working set is the number Task Manager
  shows in its "Memory" column. It saves a screenshot of every run so that rendering can be
  checked, then closes everything the run started.

  Windows open and close on screen while it runs. Avoid using the PC during a run.

.EXAMPLE
  .\tools\bench\bench.ps1
  .\tools\bench\bench.ps1 -Configs "NORYVI default","Chrome" -Pages wikipedia,hn
  .\tools\bench\bench.ps1 -ServoExe C:\servo\servoshell.exe -Configs Servo
  .\tools\bench\bench.ps1 -MultiTab
#>
param(
    [string[]]$Configs = @(),
    [string[]]$Pages = @(),
    [string]$NoryviExe = (Join-Path $PSScriptRoot "..\..\bin\Release\net11.0-windows\win-x64\NORYVI.exe"),
    [string]$ServoExe = "",
    [int]$Settle = 10,
    [int]$MaxLoad = 45,
    [string]$OutDir = (Join-Path $PSScriptRoot "results"),
    [switch]$MultiTab
)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $OutDir | Out-Null
$dataRoot = Join-Path $env:TEMP "noryvi-bench"

Add-Type -AssemblyName System.Drawing
if (-not ("NoryviBench.M" -as [type])) {
Add-Type @"
using System; using System.Runtime.InteropServices;
namespace NoryviBench {
public static class M {
  [StructLayout(LayoutKind.Sequential)] struct PMC { public uint cb, pf; public UIntPtr peakWs, ws, a, b, c, d, pagefile, peakPagefile, priv, privWs; public ulong shared; }
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, int pid);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll", EntryPoint="K32GetProcessMemoryInfo")] static extern bool GPMI(IntPtr h, ref PMC c, uint cb);
  public static long PrivWs(int pid) { IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return 0;
    try { var c = new PMC(); c.cb = (uint)Marshal.SizeOf(typeof(PMC)); return GPMI(h, ref c, c.cb) ? (long)c.privWs : 0; } finally { CloseHandle(h); } }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  public struct RECT { public int L, T, R, B; }
} }
"@ }

$chrome = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
$edge   = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$chromeFlags = '--no-first-run --no-default-browser-check --disable-sync --window-position=50,50 --window-size=1280,800'

$allPages = [ordered]@{
    wikipedia = "https://en.wikipedia.org/wiki/Web_browser"
    hn        = "https://news.ycombinator.com/"
    github    = "https://github.com/servo/servo"
    bbc       = "https://www.bbc.com/news"
    youtube   = "https://www.youtube.com/"
}
if ($Pages.Count) { $sel = [ordered]@{}; foreach ($k in $Pages) { $sel[$k] = $allPages[$k] }; $allPages = $sel }

$allConfigs = [ordered]@{
    "Chrome"                    = @{ kind = 'chromium'; exe = $chrome }
    "Edge"                      = @{ kind = 'chromium'; exe = $edge }
    "Servo"                     = @{ kind = 'servo' }
    "WebView2 plain"            = @{ kind = 'noryvi'; eco = $false; gpu = $true;  extra = '' }
    "NORYVI eco+GPU"            = @{ kind = 'noryvi'; eco = $true;  gpu = $true;  extra = '' }
    "NORYVI default"            = @{ kind = 'noryvi'; eco = $true;  gpu = $false; extra = '' }
    "NORYVI +V8 lite"           = @{ kind = 'noryvi'; eco = $true;  gpu = $false; extra = '--js-flags=--lite-mode' }
    "NORYVI +no site isolation" = @{ kind = 'noryvi'; eco = $true;  gpu = $false; extra = '--disable-site-isolation-trials' }
}
if (-not $Configs.Count) {
    $Configs = @($allConfigs.Keys | Where-Object {
        $c = $allConfigs[$_]
        ($c.kind -eq 'noryvi' -and (Test-Path $NoryviExe)) -or
        ($c.kind -eq 'chromium' -and (Test-Path $c.exe)) -or
        ($c.kind -eq 'servo' -and $ServoExe -and (Test-Path $ServoExe)) })
}
if (-not (Test-Path $NoryviExe)) { Write-Warning "NORYVI not found at $NoryviExe. Run 'dotnet build -c Release' first." }

function Get-Tree([int]$rootPid) {
    $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId
    $ids = New-Object System.Collections.Generic.HashSet[int]; [void]$ids.Add($rootPid)
    do { $added = $false
         foreach ($p in $all) { if ($ids.Contains([int]$p.ParentProcessId) -and $ids.Add([int]$p.ProcessId)) { $added = $true } } } while ($added)
    return , $ids
}
function Measure-Tree([int]$rootPid) {
    $ids = Get-Tree $rootPid; $t = 0
    foreach ($id in $ids) { $t += [NoryviBench.M]::PrivWs($id) }
    return @{ bytes = $t; count = $ids.Count; ids = $ids }
}
function Save-Shot($ids, [string]$file) {
    foreach ($id in $ids) {
        $p = Get-Process -Id $id -ErrorAction SilentlyContinue
        if (-not $p -or $p.MainWindowHandle -eq 0) { continue }
        $r = New-Object NoryviBench.M+RECT; [NoryviBench.M]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
        $w = $r.R - $r.L; $h = $r.B - $r.T; if ($w -lt 100) { continue }
        $bmp = New-Object System.Drawing.Bitmap $w, $h; $g = [System.Drawing.Graphics]::FromImage($bmp)
        $hdc = $g.GetHdc(); [NoryviBench.M]::PrintWindow($p.MainWindowHandle, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc)
        $bmp.Save($file); $g.Dispose(); $bmp.Dispose(); return
    }
}
function Wait-Loaded([int]$rootPid) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt $MaxLoad) {
        Start-Sleep -Milliseconds 700
        foreach ($id in (Get-Tree $rootPid)) {
            $t = (Get-Process -Id $id -ErrorAction SilentlyContinue).MainWindowTitle
            if ($t -and $t -notmatch '^(Servo|New Tab|NORYVI|Loading.*|Untitled.*)$' -and $t -notmatch '^https?://') {
                return @{ title = $t; seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1) } }
        }
    }
    return @{ title = '(not loaded)'; seconds = $MaxLoad }
}
function Start-Browser($cfg, [string]$tmp, [string[]]$urls, [string]$saver = 'Strong', [int]$visitAll = 0) {
    switch ($cfg.kind) {
        'chromium' { return Start-Process $cfg.exe -ArgumentList ("--user-data-dir=`"$tmp`" $chromeFlags " + ($urls -join ' ')) -PassThru }
        'servo'    { return Start-Process $ServoExe -ArgumentList "--config-dir=`"$tmp`" $($urls[0])" -PassThru }
        'noryvi'   {
            @{ EcoEngine = $cfg.eco; GpuAcceleration = $cfg.gpu; ExtraBrowserArgs = $cfg.extra; MemorySaver = $saver
               RestoreSession = $false; WinX = 50; WinY = 50; WinW = 1280; WinH = 800 } |
                ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $tmp "settings.json")
            $env:NORYVI_HOME = $tmp
            $args2 = @($urls); if ($visitAll -gt 0) { $args2 = @("--visit-all=$visitAll") + $urls }
            $p = Start-Process $NoryviExe -ArgumentList $args2 -PassThru
            Remove-Item Env:NORYVI_HOME
            return $p
        }
    }
}
function Stop-Browser($cfg, $p) {
    if ($cfg.kind -eq 'noryvi') { $p.CloseMainWindow() | Out-Null; if (-not $p.WaitForExit(8000)) { $p.Kill() } }
    foreach ($id in (Get-Tree $p.Id)) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 3
}
function New-TempDir([string]$name) {
    $tmp = Join-Path $dataRoot ($name -replace '[^\w]', '_')
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue }
    New-Item -ItemType Directory -Force $tmp | Out-Null
    return $tmp
}

$results = @()
if (-not $MultiTab) {
    foreach ($name in $Configs) {
        $cfg = $allConfigs[$name]
        foreach ($page in $allPages.Keys) {
            $tmp = New-TempDir "$name`_$page"
            $p = Start-Browser $cfg $tmp @($allPages[$page])
            $load = Wait-Loaded $p.Id
            Start-Sleep -Seconds $Settle
            $samples = @(); $m = $null
            for ($i = 0; $i -lt 3; $i++) { $m = Measure-Tree $p.Id; $samples += $m.bytes; Start-Sleep -Seconds 2 }
            $mb = [math]::Round((($samples | Measure-Object -Average).Average) / 1MB, 1)
            Save-Shot $m.ids (Join-Path $OutDir (($name -replace '[^\w]', '_') + "_$page.png"))
            $row = [pscustomobject]@{ Config = $name; Page = $page; MB = $mb; Processes = $m.count; LoadSeconds = $load.seconds; Title = $load.title }
            $results += $row
            "{0,-28} {1,-10} {2,8} MB  ({3} processes)" -f $name, $page, $mb, $m.count
            Stop-Browser $cfg $p
        }
    }
    "`nAverage per configuration:"
    $results | Group-Object Config | ForEach-Object {
        "{0,-28} {1,8:N1} MB" -f $_.Name, ($_.Group | Measure-Object MB -Average).Average }
} else {
    # Five tabs. Chrome and Edge load all five at once. NORYVI visits each tab for 8 s, as a person
    # would, and then its memory saver does its job. Measured at 50 s and 90 s.
    $urls = @($allPages.Values)
    $runs = [ordered]@{}
    foreach ($n in @("Chrome", "Edge")) { if ($Configs -contains $n) { $runs["$n (5 tabs)"] = @{ cfg = $allConfigs[$n]; saver = '' } } }
    foreach ($s in @("Strong", "Balanced", "Extreme")) { $runs["NORYVI $s saver"] = @{ cfg = $allConfigs["NORYVI default"]; saver = $s } }
    foreach ($name in $runs.Keys) {
        $run = $runs[$name]
        $tmp = New-TempDir "multi_$name"
        $p = Start-Browser $run.cfg $tmp $urls $run.saver 8
        Start-Sleep -Seconds 50; $a = Measure-Tree $p.Id
        Start-Sleep -Seconds 40; $b = Measure-Tree $p.Id
        Save-Shot $b.ids (Join-Path $OutDir ("multi_" + ($name -replace '[^\w]', '_') + ".png"))
        $results += [pscustomobject]@{ Config = $name; MB_at_50s = [math]::Round($a.bytes / 1MB, 1); MB_at_90s = [math]::Round($b.bytes / 1MB, 1) }
        "{0,-24} at 50 s: {1,7:N1} MB   at 90 s: {2,7:N1} MB" -f $name, ($a.bytes / 1MB), ($b.bytes / 1MB)
        Stop-Browser $run.cfg $p
    }
}
$csv = Join-Path $OutDir ("results-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".csv")
$results | Export-Csv -NoTypeInformation -Encoding utf8 $csv
"`nSaved $csv"
