#requires -Version 7.3
[CmdletBinding()]
param([string]$Compiler = 'ISCC.exe')

$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or -not [Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell on Windows.' }
$id = [guid]::NewGuid().ToString('N')
$root = [IO.Directory]::CreateTempSubdirectory('MBF-installer-test-')
$payload = $root.CreateSubdirectory('payload').FullName
$installed = Join-Path $root.FullName 'Installed copy'
$exe = Join-Path $installed 'MatroskaBatchFlow.exe'
$standalone = $root.CreateSubdirectory('Standalone copy').FullName
$registration = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MBF.Test.${id}_is1"

function Build-Fixture($version, $binary) {
    Copy-Item -LiteralPath (Join-Path ([Environment]::SystemDirectory) $binary) -Destination (Join-Path $payload 'MatroskaBatchFlow.exe') -Force
    & $Compiler /Q "/DTestId=$id" "/DAppVersion=$version" "/DPublishDir=$payload" "/O$($root.FullName)" "/F$version" (Join-Path $PSScriptRoot 'UpgradeModes.iss')
    if ($LASTEXITCODE -ne 0) { throw "Could not compile $version fixture." }
}

function Test-Setup($version, $expectedLog, [bool]$success, $destination = $installed) {
    $log = Join-Path $root.FullName "$([guid]::NewGuid()).log"
    $args = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$log`""
    if ($destination) { $args += " /DIR=`"$destination`"" }
    $process = Start-Process (Join-Path $root.FullName "$version.exe") $args -PassThru -Wait
    if (($process.ExitCode -eq 0) -ne $success -or -not (Select-String -LiteralPath $log -SimpleMatch $expectedLog -Quiet)) {
        throw "Unexpected setup result for $version (exit $($process.ExitCode)); expected '$expectedLog'.`n$(Get-Content -LiteralPath $log -Tail 18 | Out-String)"
    }
}

try {
    Build-Fixture '0.13.9' 'where.exe'
    Build-Fixture '0.13.10' 'whoami.exe'
    $standaloneExe = Join-Path $standalone 'MatroskaBatchFlow.exe'
    Copy-Item -LiteralPath (Join-Path ([Environment]::SystemDirectory) 'where.exe') -Destination $standaloneExe
    $oldHash = (Get-FileHash $standaloneExe).Hash
    $newHash = (Get-FileHash (Join-Path $payload 'MatroskaBatchFlow.exe')).Hash

    Test-Setup '0.13.10' 'Choose a different installation folder' $false $standalone
    Test-Setup '0.13.9' 'Ready page: &Install |' $true
    if ((Get-ItemPropertyValue $registration 'DisplayVersion') -ne '0.13.9' -or
        (Get-FileHash $exe).Hash -ne $oldHash) { throw 'Fresh install did not register or install the expected version.' }
    $testName = "Matroska Batch Flow Test $id"
    Test-Setup '0.13.10' 'Use the existing installation folder' $false $standalone
    Test-Setup '0.13.10' "Ready page: &Update | Update $testName from 0.13.9 to 0.13.10." $true $null
    if ((Get-FileHash $exe).Hash -ne $newHash) { throw 'Update did not replace the installed program.' }

    Copy-Item -LiteralPath $standaloneExe -Destination $exe -Force
    Test-Setup '0.13.10' "Ready page: &Reinstall | Reinstall $testName 0.13.10." $true $null
    if ((Get-FileHash $exe).Hash -ne $newHash) { throw 'Reinstall did not restore the installed program.' }
    Test-Setup '0.13.9' 'Downgrades are not supported' $false
    if ((Get-ItemPropertyValue $registration 'DisplayVersion') -ne '0.13.10' -or
        (Get-FileHash $exe).Hash -ne $newHash -or (Get-FileHash $standaloneExe).Hash -ne $oldHash) {
        throw 'Setup changed the registered version, installed program, or standalone copy unexpectedly.'
    }

    Set-ItemProperty $registration 'DisplayVersion' '0.13.10.0.99'
    Test-Setup '0.13.10' 'could not verify the installed version' $false
    Write-Output 'Passed: Install, Update, Reinstall, blocked downgrade, unreadable version, and separate standalone copy.'
}
finally {
    $uninstaller = Join-Path $installed 'unins000.exe'
    if (Test-Path -LiteralPath $uninstaller) {
        $process = Start-Process $uninstaller '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
        if ($process.ExitCode -ne 0) { throw "Test uninstall failed: $($process.ExitCode). Files remain in $($root.FullName)." }
    }
    $root.Delete($true)
}
