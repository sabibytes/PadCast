<#
.SYNOPSIS
    Checks that the bundled UxPlay works on its own, without MSYS2 on PATH.

.PARAMETER Bundle
    The bundle folder made by bundle-uxplay.sh (contains bin\uxplay.exe).
.PARAMETER GstLaunch
    Path to gst-launch-1.0.exe from MSYS2, used the same way to check HTTPS downloads (videos from apps).
.PARAMETER GstInspect
    Path to gst-inspect-1.0.exe from MSYS2. It's copied into a throwaway copy of the
    bundle (never into the release) so the check uses only the bundled plugins and DLLs.
#>
param(
    [Parameter(Mandatory)] [string]$Bundle,
    [Parameter(Mandatory)] [string]$GstInspect,
    [string]$GstLaunch
)
$ErrorActionPreference = 'Stop'

$Bundle = (Resolve-Path $Bundle).Path
$test = Join-Path $env:RUNNER_TEMP 'bundle-test'
if (Test-Path $test) { Remove-Item -Recurse -Force $test }
Copy-Item -Recurse $Bundle $test
Copy-Item $GstInspect (Join-Path $test 'bin')
if ($GstLaunch) { Copy-Item $GstLaunch (Join-Path $test 'bin') }

# Same isolated environment PadCast uses for the bundled copy.
$env:PATH = "$test\bin;$env:SystemRoot\System32;$env:SystemRoot"
$env:GST_PLUGIN_SYSTEM_PATH_1_0 = "$test\lib\gstreamer-1.0"
$env:GST_PLUGIN_SYSTEM_PATH = $env:GST_PLUGIN_SYSTEM_PATH_1_0
Remove-Item Env:GST_PLUGIN_PATH, Env:GST_PLUGIN_PATH_1_0 -ErrorAction SilentlyContinue
$env:GST_PLUGIN_SCANNER_1_0 = "$test\libexec\gstreamer-1.0\gst-plugin-scanner.exe"
$env:GST_REGISTRY_1_0 = Join-Path $test 'registry.bin'
$env:GIO_MODULE_DIR = "$test\lib\gio\modules"
Remove-Item Env:GIO_EXTRA_MODULES -ErrorAction SilentlyContinue

$failed = $false

# ---- 1. Every element UxPlay and PadCast use must load.
$required = 'appsrc', 'queue', 'filesink', 'decodebin', 'typefind',
    'avdec_aac', 'avdec_alac', 'avdec_h264', 'avdec_h265',
    'audioconvert', 'audioresample', 'volume', 'level',
    'h264parse', 'h265parse', 'aacparse', 'videoconvert', 'videoscale', 'videoflip',
    'autovideosink', 'autoaudiosink', 'mp4mux', 'rtph264pay', 'rtph265pay', 'udpsink',
    'imagefreeze', 'textoverlay', 'jpegdec',
    'playbin', 'playbin3', 'souphttpsrc', 'hlsdemux', 'hlsdemux2', 'tsdemux', 'qtdemux'
# These need a GPU or sound card. CI machines may have neither, so only warn.
$hardware = 'd3d11videosink', 'd3d12videosink', 'wasapisink'

$inspect = Join-Path $test 'bin\gst-inspect-1.0.exe'
foreach ($e in $required + $hardware) {
    & $inspect --exists $e 2>$null
    if ($LASTEXITCODE -eq 0) {
        Write-Host "  ok       $e"
    } elseif ($hardware -contains $e) {
        Write-Host "  warning  $e not available here (needs hardware the CI machine may lack)"
    } else {
        Write-Host "  MISSING  $e" -ForegroundColor Red
        $failed = $true
    }
}

# ---- 2. HTTPS downloads must work (videos from apps): libsoup and the GIO TLS module load.
if ($GstLaunch) {
    $launch = Join-Path $test 'bin\gst-launch-1.0.exe'
    $https = $false
    for ($try = 1; $try -le 3 -and -not $https; $try++) {
        $out = & $launch -q souphttpsrc location=https://www.youtube.com/ num-buffers=1 '!' fakesink 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0) { $https = $true }
        else {
            Write-Host "  try $try failed: $($out.Trim())"
            if ($out -match 'TLS|SSL|certificate') { break }   # a missing TLS module won't fix itself
            Start-Sleep -Seconds 3
        }
    }
    if ($https) { Write-Host '  ok       HTTPS download (souphttpsrc + TLS)' }
    else { Write-Host '  FAILED   HTTPS download (souphttpsrc + TLS)' -ForegroundColor Red; $failed = $true }
}

# ---- 3. uxplay.exe must start and open its server socket.
$log = Join-Path $test 'uxplay.log'
$p = Start-Process (Join-Path $test 'bin\uxplay.exe') -ArgumentList '-n', 'PadCastCI', '-nh', '-vs', '0', '-as', '0', '-p' `
    -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow
$ok = $false
for ($i = 0; $i -lt 30 -and -not $p.HasExited; $i++) {
    Start-Sleep -Seconds 1
    if ((Get-Content $log -Raw -ErrorAction SilentlyContinue) -match 'Initialized server socket') { $ok = $true; break }
}
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
Write-Host "---- uxplay output ----"
Get-Content $log, "$log.err" -ErrorAction SilentlyContinue | Select-Object -First 60
if ($ok) { Write-Host 'uxplay.exe started and is listening.' -ForegroundColor Green }
else { Write-Host 'uxplay.exe did not reach "Initialized server socket".' -ForegroundColor Red; $failed = $true }

if ($failed) { throw 'Bundle test failed.' }
Write-Host 'Bundle test passed.' -ForegroundColor Green
