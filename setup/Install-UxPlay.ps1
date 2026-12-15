<#
.SYNOPSIS
    Installs UxPlay (the AirPlay engine PadCast uses) on Windows.

.DESCRIPTION
    1. Installs MSYS2 to C:\msys64 if it isn't there yet.
    2. Installs the compiler, GStreamer and its plugins with pacman (UCRT64 environment).
    3. Downloads UxPlay from GitHub, applies a one-line patch so its log reaches PadCast live,
       builds it and installs uxplay.exe to C:\msys64\ucrt64\bin.
    4. Optionally adds a Windows Firewall rule (asks for admin rights).

    Run it again any time to update UxPlay.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\setup\Install-UxPlay.ps1
#>
[CmdletBinding()]
param(
    [string]$Msys2Root = 'C:\msys64',
    # Git branch or tag of UxPlay to build.
    [string]$UxPlayRef = 'master',
    [switch]$SkipFirewall
)

$ErrorActionPreference = 'Stop'

function Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }

$bash = Join-Path $Msys2Root 'usr\bin\bash.exe'

# Runs a bash script inside MSYS2's UCRT64 environment.
function Invoke-Msys2([string]$script, [string]$what, [switch]$AllowFailure) {
    $tmpDir = Join-Path $Msys2Root 'tmp'
    New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null
    $file = Join-Path $tmpDir 'padcast-setup.sh'
    # bash needs LF line endings and no BOM.
    [IO.File]::WriteAllText($file, ($script -replace "`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
    $env:MSYSTEM = 'UCRT64'
    $env:CHERE_INVOKING = '1'
    & $bash -l /tmp/padcast-setup.sh
    if ($LASTEXITCODE -ne 0) {
        if ($AllowFailure) { Write-Host "($what ended with exit code $LASTEXITCODE - continuing)" -ForegroundColor DarkGray }
        else { throw "$what failed (exit code $LASTEXITCODE). See the output above." }
    }
}

# ---------------------------------------------------------------- 1. MSYS2
Step 'Checking MSYS2'
if (-not (Test-Path $bash)) {
    $winget = Get-Command winget -ErrorAction SilentlyContinue
    if ($winget -and $Msys2Root -eq 'C:\msys64') {
        Write-Host 'Installing MSYS2 with winget...'
        winget install --id MSYS2.MSYS2 -e --accept-package-agreements --accept-source-agreements
    }
    if (-not (Test-Path $bash)) {
        Write-Host 'Downloading the MSYS2 installer from GitHub...'
        $installer = Join-Path $env:TEMP 'msys2-x86_64-latest.exe'
        Invoke-WebRequest 'https://github.com/msys2/msys2-installer/releases/latest/download/msys2-x86_64-latest.exe' `
            -OutFile $installer -UseBasicParsing
        & $installer in --confirm-command --accept-messages --root ($Msys2Root -replace '\\', '/') | Out-Host
    }
    if (-not (Test-Path $bash)) { throw "MSYS2 is still not installed at $Msys2Root." }
} else {
    Write-Host "Found MSYS2 at $Msys2Root"
}

# ---------------------------------------------------------------- 2. Packages
Step 'Updating MSYS2 (this can take a few minutes the first time)'
# The first update can replace the core runtime (msys2-runtime, pacman). When it does, pacman
# closes every MSYS2 process on purpose, including our shell, so a non-zero exit is expected here.
# The second run then updates everything else and must succeed.
Invoke-Msys2 'pacman -Syu --noconfirm' 'MSYS2 core update (1/2)' -AllowFailure
Invoke-Msys2 'pacman -Syu --noconfirm' 'MSYS2 update (2/2)'

Step 'Installing compiler, GStreamer and plugins'
$packages = @(
    'git'
    'mingw-w64-ucrt-x86_64-gcc'
    'mingw-w64-ucrt-x86_64-cmake'
    'mingw-w64-ucrt-x86_64-ninja'
    'mingw-w64-ucrt-x86_64-pkgconf'
    'mingw-w64-ucrt-x86_64-openssl'
    'mingw-w64-ucrt-x86_64-libplist'
    'mingw-w64-ucrt-x86_64-gstreamer'
    'mingw-w64-ucrt-x86_64-gst-plugins-base'
    'mingw-w64-ucrt-x86_64-gst-plugins-good'
    'mingw-w64-ucrt-x86_64-gst-plugins-bad'
    'mingw-w64-ucrt-x86_64-gst-libav'
) -join ' '
Invoke-Msys2 "pacman -S --needed --noconfirm $packages" 'Package install'

# ---------------------------------------------------------------- 3. UxPlay
Step "Building UxPlay ($UxPlayRef)"
$build = @"
set -e
mkdir -p ~/src
cd ~/src
if [ -d UxPlay/.git ]; then
    cd UxPlay
    git checkout -- uxplay.cpp
    git fetch --depth 1 origin '$UxPlayRef'
    git checkout -q FETCH_HEAD
else
    git clone --depth 1 --branch '$UxPlayRef' https://github.com/FDH2/UxPlay
    cd UxPlay
fi

# PadCast patch: make stdout unbuffered so status lines reach the GUI immediately.
if ! grep -q 'PadCast: unbuffered' uxplay.cpp; then
    sed -i 's|^    std::vector<char> server_hw_addr;`$|&\n    setvbuf(stdout, NULL, _IONBF, 0); /* PadCast: unbuffered output so the GUI sees log lines live */|' uxplay.cpp
fi
if grep -q 'PadCast: unbuffered' uxplay.cpp; then
    echo 'Applied the PadCast log patch.'
else
    echo 'WARNING: could not apply the log patch (UxPlay changed). PadCast still works, but its status may lag.'
fi

# PadCast patch: with -restrict, a client that sends no deviceID is refused too (UxPlay lets it in).
sed -i 's|^    if (restrict_clients \&\& deviceid) {`$|    if (restrict_clients) { /* PadCast: no deviceID, no entry */|' uxplay.cpp
sed -i 's|^        \*admit = check_client(deviceid);`$|        *admit = deviceid != NULL \&\& check_client(deviceid);|' uxplay.cpp
sed -i 's|^                 deviceid);`$|                 deviceid ? deviceid : "(no DeviceID)");|' uxplay.cpp
if grep -q 'PadCast: no deviceID, no entry' uxplay.cpp; then
    echo 'Applied the PadCast access patch.'
else
    echo 'WARNING: could not apply the access patch (UxPlay changed).'
fi

rm -rf build
mkdir build
cd build
cmake -G Ninja ..
ninja
cmake --install . --prefix /ucrt64
"@
Invoke-Msys2 $build 'UxPlay build'

$uxplay = Join-Path $Msys2Root 'ucrt64\bin\uxplay.exe'
if (-not (Test-Path $uxplay)) { throw "Build finished but $uxplay is missing." }
Write-Host "Installed: $uxplay" -ForegroundColor Green

# ---------------------------------------------------------------- 4. Firewall
if (-not $SkipFirewall) {
    Step 'Windows Firewall'
    $answer = Read-Host 'Add a firewall rule so the iPad can connect? Needs admin rights. [Y/n]'
    if ($answer -notmatch '^[nN]') {
        $rule = "Remove-NetFirewallRule -DisplayName 'PadCast (UxPlay AirPlay receiver)' -ErrorAction SilentlyContinue; " +
                "New-NetFirewallRule -DisplayName 'PadCast (UxPlay AirPlay receiver)' -Direction Inbound " +
                "-Program '$($uxplay -replace "'", "''")' -Action Allow -Profile Private -Protocol Any | Out-Null"
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($rule))
        try {
            $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru `
                -ArgumentList "-NoProfile -ExecutionPolicy Bypass -EncodedCommand $encoded"
            if ($p.ExitCode -eq 0) { Write-Host 'Firewall rule added (Private networks).' -ForegroundColor Green }
            else { Write-Warning 'Adding the firewall rule failed. You can retry from PadCast > Advanced.' }
        } catch {
            Write-Warning 'Admin prompt cancelled. You can add the rule later from PadCast > Advanced.'
        }
    }
    $profiles = Get-NetConnectionProfile -ErrorAction SilentlyContinue | Where-Object NetworkCategory -eq 'Public'
    foreach ($p in $profiles) {
        Write-Warning "Network '$($p.Name)' is set to Public. Switch it to Private in Windows Settings, or the iPad won't find PadCast."
    }
}

Step 'Done'
Write-Host 'Start PadCast and press F5. PadCast finds uxplay.exe automatically.'
