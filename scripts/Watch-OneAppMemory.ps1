<#
.SYNOPSIS
Records the memory of the installed One App during normal use. It only reads.

.DESCRIPTION
Waits for "One App.exe" to start, then every few seconds reads each process of One App
(the app and its WebView2 processes) and writes one CSV row per process. It does not
open, focus or control One App, and it reads no page content, cookies or profile data.
Memory is the private working set (Task Manager's "Memory" column) and private commit.
It stops when One App closes, at -MaxMinutes of recording, or after -WaitMinutes
without a start.
#>
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot "..\artifacts\memory-$(Get-Date -Format yyyyMMdd-HHmmss)"),
    [double]$WaitMinutes = 110,
    [double]$MaxMinutes = 60,
    [double]$SampleSeconds = 5
)
$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class OneAppMemory
{
    [StructLayout(LayoutKind.Sequential)]
    struct Counters
    {
        public uint cb, PageFaultCount;
        public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage,
            PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr p, out long c, out long e, out long k, out long u);
    [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr p, ref Counters c, uint size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);

    // Private working set MB, private commit MB, working set MB, CPU seconds; null if the process is gone.
    public static double[] Read(uint pid)
    {
        var h = OpenProcess(0x1000 | 0x0010, false, pid); // query limited information, VM read
        if (h == IntPtr.Zero) return null;
        try
        {
            var c = new Counters { cb = (uint)Marshal.SizeOf(typeof(Counters)) };
            if (!GetProcessMemoryInfo(h, ref c, c.cb)) return null;
            long cr, ex, k, u;
            GetProcessTimes(h, out cr, out ex, out k, out u);
            const double Mb = 1048576.0;
            return new[] { (ulong)c.PrivateWorkingSetSize / Mb, (ulong)c.PrivateUsage / Mb, (ulong)c.WorkingSetSize / Mb, (k + u) / 1e7 };
        }
        finally { CloseHandle(h); }
    }

    // tray, minimized, foreground or background.
    public static string WindowState(uint pid, IntPtr mainWindow)
    {
        if (mainWindow == IntPtr.Zero) return "tray";
        if (IsIconic(mainWindow)) return "minimized";
        uint fg;
        GetWindowThreadProcessId(GetForegroundWindow(), out fg);
        return fg == pid ? "foreground" : "background";
    }
}
'@

function Get-Kind([string]$commandLine) {
    if ($commandLine -match '--type=renderer') { return 'renderer' }
    if ($commandLine -match '--type=gpu-process') { return 'gpu' }
    if ($commandLine -match '--type=crashpad-handler') { return 'crashpad' }
    if ($commandLine -match '--utility-sub-type=([\w.]+)') { return "utility:$($Matches[1])" }
    if ($commandLine -match '--type=(\S+)') { return $Matches[1] }
    return 'browser'
}

New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$csv = Join-Path $OutputDirectory 'samples.csv'
$writer = [System.IO.StreamWriter]::new($csv, $false, [System.Text.UTF8Encoding]::new($false))
$writer.WriteLine('time,elapsed_s,window,pid,kind,private_ws_mb,private_commit_mb,ws_mb,cpu_s')
$writer.AutoFlush = $true

$waitUntil = (Get-Date).AddMinutes($WaitMinutes)
$app = $null
while (-not $app -and (Get-Date) -lt $waitUntil) {
    $app = Get-Process -Name 'One App' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $app) { Start-Sleep -Seconds 5 }
}
if (-not $app) { $writer.Dispose(); "One App did not start within $WaitMinutes minutes."; exit 0 }

$appPid = [uint32]$app.Id
$start = Get-Date
"Recording One App (process $appPid) from $($start.ToString('HH:mm:ss')) into $csv"
$kinds = @{}
$rows = 0
while (((Get-Date) - $start).TotalMinutes -lt $MaxMinutes) {
    $app = Get-Process -Id $appPid -ErrorAction SilentlyContinue
    if (-not $app) { break }
    $all = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" -Property ProcessId, ParentProcessId, CommandLine
    # The app and every process below it.
    $tree = @{ $appPid = 'host' }
    do {
        $added = $false
        foreach ($p in $all) {
            if (-not $tree.ContainsKey([uint32]$p.ProcessId) -and $tree.ContainsKey([uint32]$p.ParentProcessId)) {
                $id = [uint32]$p.ProcessId
                if (-not $kinds.ContainsKey($id)) { $kinds[$id] = Get-Kind $p.CommandLine }
                $tree[$id] = $kinds[$id]
                $added = $true
            }
        }
    } while ($added)
    $now = Get-Date
    $window = [OneAppMemory]::WindowState($appPid, $app.MainWindowHandle)
    $elapsed = [math]::Round(($now - $start).TotalSeconds, 1)
    foreach ($id in $tree.Keys) {
        $m = [OneAppMemory]::Read($id)
        if (-not $m) { continue }
        # Invariant numbers: a decimal comma would add columns.
        $writer.WriteLine([string]::Format([cultureinfo]::InvariantCulture, '{0},{1},{2},{3},{4},{5:F1},{6:F1},{7:F1},{8:F2}', $now.ToString('HH:mm:ss'), $elapsed, $window, $id, $tree[$id], $m[0], $m[1], $m[2], $m[3]))
        $rows++
    }
    Start-Sleep -Milliseconds ([int]($SampleSeconds * 1000))
}
$writer.Dispose()
$minutes = [math]::Round(((Get-Date) - $start).TotalMinutes, 1)
$state = if (Get-Process -Id $appPid -ErrorAction SilentlyContinue) { 'still open' } else { 'closed' }
"Recorded $rows rows over $minutes minutes; One App is $state. Data: $csv"
