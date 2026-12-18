<#
.SYNOPSIS
    Installs the Store package on the CI machine the way Windows would, starts PadCast from it and removes it.

.DESCRIPTION
    Windows only installs signed packages, so a copy is signed with a throwaway certificate whose subject
    matches the package's Publisher, and that certificate is trusted on this machine only.
    Needs administrator rights (GitHub's Windows runners have them).
#>
param(
    [Parameter(Mandatory)] [string]$Package,
    [Parameter(Mandatory)] [string]$Publisher
)
$ErrorActionPreference = 'Stop'

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe |
    Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $signtool) { throw 'signtool.exe not found' }

$copy = Join-Path $env:RUNNER_TEMP 'store-test.msix'
Copy-Item $Package $copy -Force

$cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature `
    -FriendlyName 'PadCast CI test' -CertStoreLocation 'Cert:\CurrentUser\My' `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
$pfx = Join-Path $env:RUNNER_TEMP 'store-test.pfx'
$password = ConvertTo-SecureString -String ([guid]::NewGuid().ToString()) -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $password | Out-Null
$plain = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($password))
& $signtool.FullName sign /fd SHA256 /f $pfx /p $plain $copy
if ($LASTEXITCODE -ne 0) { throw 'signing the test copy failed' }
$cer = Join-Path $env:RUNNER_TEMP 'store-test.cer'
Export-Certificate -Cert $cert -FilePath $cer | Out-Null
Import-Certificate -FilePath $cer -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null

$failed = $false
Add-AppxPackage -Path $copy
$installed = Get-AppxPackage | Where-Object { $_.PublisherId -and $_.Publisher -eq $Publisher }
if (-not $installed) { throw 'The package did not install.' }
Write-Host "Installed: $($installed.Name) $($installed.Version) in $($installed.InstallLocation)"
foreach ($f in 'PadCast.exe', 'uxplay\bin\uxplay.exe', 'resources.pri', 'Assets\StoreLogo.scale-100.png') {
    if (Test-Path (Join-Path $installed.InstallLocation $f)) { Write-Host "  ok       $f" }
    else { Write-Host "  MISSING  $f" -ForegroundColor Red; $failed = $true }
}

# The firewall rule from the manifest.
$rules = Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue |
    Where-Object { $_.Program -like '*uxplay.exe' -and $_.Program -like '*WindowsApps*' }
if ($rules) { Write-Host "  ok       firewall rule for the packaged uxplay.exe ($(@($rules).Count))" }
else { Write-Host '  warning  no firewall rule found for the packaged uxplay.exe' -ForegroundColor Yellow }

# Start it the way the Start menu does and check it stays up.
$aumid = "$($installed.PackageFamilyName)!PadCast"
Start-Process explorer.exe "shell:AppsFolder\$aumid"
$running = $null
for ($i = 0; $i -lt 20 -and -not $running; $i++) {
    Start-Sleep -Seconds 1
    $running = Get-Process PadCast -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$($installed.InstallLocation)*" }
}
if ($running) {
    Start-Sleep -Seconds 8
    if ($running.HasExited) { Write-Host '  FAILED   PadCast closed right after starting' -ForegroundColor Red; $failed = $true }
    else { Write-Host "  ok       PadCast runs from the package ($aumid)" }
    Get-Process PadCast, uxplay -ErrorAction SilentlyContinue | Stop-Process -Force
} else {
    Write-Host '  FAILED   PadCast did not start from the package' -ForegroundColor Red
    $failed = $true
}

Start-Sleep -Seconds 2
Remove-AppxPackage -Package $installed.PackageFullName
if (Get-AppxPackage -Name $installed.Name) { Write-Host '  FAILED   the package is still installed' -ForegroundColor Red; $failed = $true }
else { Write-Host '  ok       removed' }

if ($failed) { throw 'Store package test failed.' }
Write-Host 'STORE PACKAGE OK' -ForegroundColor Green
