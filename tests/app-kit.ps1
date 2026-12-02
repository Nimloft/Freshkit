$ErrorActionPreference='Stop'
# Offline app kit: manifest parsing and silent-install choice. Temp folders and fake files only; nothing is installed.
$root=Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $root 'src\payload\Install-Chocolatey.Core.psm1') -Force -DisableNameChecking
$module=Get-Module 'Install-Chocolatey.Core'
function Assert([bool]$Condition,[string]$Name){if(-not $Condition){throw "FAIL: $Name"}}
$dir=Join-Path ([IO.Path]::GetTempPath()) ('freshkit-appkit-'+[guid]::NewGuid().ToString('N'))
function Kit([string]$Name,[string]$Yaml,[string]$File){
    $d=Join-Path $dir $Name;[IO.Directory]::CreateDirectory($d)|Out-Null
    if($Yaml){[IO.File]::WriteAllText((Join-Path $d 'manifest.yaml'),$Yaml)}
    if($File){[IO.File]::WriteAllBytes((Join-Path $d $File),[byte[]](1..64))}
    return $d
}
function Get-Kit([string]$Path){& $module {param($p) Get-SetupKitInstaller $p} $Path}
function Get-Command2($Kit,[string]$Override=''){& $module {param($k,$o) Get-SetupKitCommand $k $o} $Kit $Override}
try{
    $nsis=Get-Kit (Kit 'nsis' "PackageIdentifier: Example.Nsis`nPackageName: Example NSIS App`nInstallerType: nullsoft`nInstallers:`n- Architecture: x64`n" 'setup.exe')
    Assert ($nsis.Type -eq 'nullsoft' -and $nsis.PackageName -eq 'Example NSIS App' -and $nsis.Extension -eq '.exe') 'manifest fields are read'
    Assert ((Get-Command2 $nsis).Arguments -eq '/S') 'NSIS installers use /S'
    $inno=Get-Kit (Kit 'inno' "PackageName: 'Inno App'`nInstallers:`n- InstallerType: inno`n" 'setup.exe')
    Assert ($inno.PackageName -eq 'Inno App' -and (Get-Command2 $inno).Arguments -like '/VERYSILENT*') 'Inno installers use /VERYSILENT and quoted names are unquoted'
    $silent=Get-Kit (Kit 'switches' "InstallerType: exe`nInstallerSwitches:`n  SilentWithProgress: /passive`n  Silent: --silent --no-launch`n" 'app.exe')
    Assert ((Get-Command2 $silent).Arguments -eq '--silent --no-launch') 'the manifest silent switch wins over the type default (and SilentWithProgress is ignored)'
    Assert ((Get-Command2 $silent '/S /D=C:\Apps').Arguments -eq '/S /D=C:\Apps') 'an installer override from Freshkit wins'
    $unknown=Get-Kit (Kit 'unknown' "InstallerType: exe`n" 'app.exe')
    Assert ($null -eq (Get-Command2 $unknown)) 'an exe without known silent switches installs online instead'
    $msi=Get-Command2 (Get-Kit (Kit 'msi' "InstallerType: wix`n" 'app.msi'))
    Assert ($msi.File -eq 'msiexec.exe' -and $msi.Arguments -match '^/i ".+app\.msi" /qn /norestart$') 'MSI installers run with msiexec /qn'
    $zip=Get-Kit (Kit 'zip' "InstallerType: zip`n" $null);Assert ($null -eq $zip) 'a folder without a supported installer is not used'
    Assert ($null -eq (Get-Kit (Kit 'nomanifest' $null 'setup.exe'))) 'an installer without its manifest is not used'
    Assert ($null -eq (Get-Kit (Join-Path $dir 'missing'))) 'a missing kit folder is ignored'
    $offlinePath=Kit 'Apps\Example.Offline' "PackageIdentifier: Example.Offline`nPackageName: Example Offline`nInstallerType: msi" 'offline.msi'
    Assert ((Get-SetupKitReadiness $offlinePath '' 'Example.Offline') -eq 'Cached installer') 'readiness uses the actual installer and matching manifest'
    Assert ((Get-SetupKitReadiness $offlinePath '' 'Other.Package') -eq 'Missing installer or matching manifest') 'another package manifest cannot claim offline readiness'
    Copy-Item -LiteralPath (Join-Path $root 'src\scripts\KitExport.ps1'),(Join-Path $root 'src\payload\Install-Chocolatey.Core.psm1') -Destination $dir
    $selection=Join-Path $dir 'selection.json'
    [IO.File]::WriteAllText($selection,'[{"Id":"Example.Offline","Parameters":""},{"Id":"Example.Missing","Parameters":""}]')
    $readiness=& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dir 'KitExport.ps1') -KitDir $dir -InspectSelection $selection|ConvertFrom-Json
    Assert ($readiness.'Example.Offline' -eq 'Cached installer' -and $readiness.'Example.Missing' -eq 'Missing installer or matching manifest') 'the kit helper checks selected apps without exporting or installing'
    & $module {
        $script:OfflineRegistered=$false
        function script:Test-SetupUninstallName {param($Name) $script:OfflineRegistered -and $Name -eq 'Example Offline'}
        function script:Test-SetupWingetInstalled {throw 'An offline install must not depend on winget registration when the uninstall entry is available.'}
        function script:Get-SetupWingetPath {throw 'App Installer is unavailable in this offline fixture.'}
        function script:Install-SetupWingetFromKit {param($App,$Id) $script:OfflineRegistered=$true;[pscustomobject]@{ExitCode=3010;PackageName='Example Offline'}}
    }
    $result=Invoke-SetupWingetApp ([pscustomobject]@{wingetId='Example.Offline';kitPath=$offlinePath;packageParameters=''})
    Assert ($result.Status -eq 'RebootRequired' -and $result.Detail -match 'offline kit') 'cached desktop apps install and report pending restarts even when winget is unavailable'
}finally{Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue}
Write-Host 'PASS offline app kit manifest parsing, silent switch choice and online fallback (temp folder only)'
