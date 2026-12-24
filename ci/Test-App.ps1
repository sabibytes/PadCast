# Starts the real app on Windows and checks what unit tests can't: only one PadCast runs at a time,
# the window comes back where it was, and a normal close saves the settings.
# Overwrites %AppData%\PadCast\settings.json, so only run it on a CI machine.
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
$settings = Join-Path $env:APPDATA 'PadCast\settings.json'

Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool p);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[Win]::SetProcessDPIAware() | Out-Null

function Check($ok, $what) {
  if (-not $ok) { throw "FAILED   $what" }
  Write-Host "  ok       $what"
}
function Start-App {
  $p = Start-Process $Exe -PassThru
  foreach ($i in 1..60) {
    Start-Sleep -Milliseconds 500; $p.Refresh()
    if ($p.HasExited) { throw "PadCast closed by itself (exit code $($p.ExitCode))" }
    if ($p.MainWindowHandle -ne 0) { Start-Sleep 3; $p.Refresh(); return $p }
  }
  throw 'PadCast showed no window'
}
function Rect($p) { $r = New-Object Win+RECT; [Win]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null; $r }
function Close-App($p) {
  $p.CloseMainWindow() | Out-Null
  if (-not $p.WaitForExit(15000)) { $p.Kill(); throw 'PadCast did not close' }
}

New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
'{ "LastSeenVersion": "99.0.0", "CheckForUpdates": false }' | Set-Content $settings

$first = Start-App
[Win]::MoveWindow($first.MainWindowHandle, 60, 40, 820, 600, $true) | Out-Null
Start-Sleep 1
$before = Rect $first

[Win]::ShowWindow($first.MainWindowHandle, 6) | Out-Null # minimize
Start-Sleep 1
Check ([Win]::IsIconic($first.MainWindowHandle)) 'minimized'
$second = Start-Process $Exe -PassThru
Check ($second.WaitForExit(20000)) 'a second PadCast closes again'
Start-Sleep 2
$first.Refresh()
Check (-not $first.HasExited) 'the first one keeps running'
Check (-not [Win]::IsIconic($first.MainWindowHandle)) 'the first one is brought back'
Close-App $first
Check ((Get-Content $settings -Raw | ConvertFrom-Json).WindowWidth -gt 0) 'window placement saved'

$again = Start-App
$after = Rect $again
Check (($before.Left, $before.Top, $before.Right, $before.Bottom -join ',') -eq ($after.Left, $after.Top, $after.Right, $after.Bottom -join ',')) `
  "same place after a restart ($($after.Left),$($after.Top) to $($after.Right),$($after.Bottom))"
[Win]::ShowWindow($again.MainWindowHandle, 3) | Out-Null # maximize
Start-Sleep 1
Close-App $again

$max = Start-App
Check ((Get-Content $settings -Raw | ConvertFrom-Json).WindowMaximized) 'maximized is remembered'
Close-App $max
Remove-Item (Split-Path $settings) -Recurse -Force
Write-Host 'APP OK'
