#requires -Version 5.1
# Freshkit elevated job: one UAC prompt for the whole setup.
# Order: offline-kit drivers -> Wi-Fi networks -> Windows tweaks (Win11Debloat) -> manufacturer/trial app removal -> engine (Chocolatey, drivers, apps).
# Settings restore runs afterwards from Freshkit itself (no elevation needed).
param([Parameter(Mandatory=$true)][string]$JobFile)
$ErrorActionPreference='Stop'
$job=Get-Content -LiteralPath $JobFile -Raw|ConvertFrom-Json
. (Join-Path $PSScriptRoot 'Freshkit.Status.ps1')
$env:FRESHKIT_STAGE_PATH=$job.StagePath
[IO.Directory]::CreateDirectory($job.LogDir)|Out-Null
try{Start-Transcript -LiteralPath $job.LogFile -Append|Out-Null}catch{}
function Step([string]$Name){Write-Host '';Write-Host ('==> '+$Name)}
function Has([string]$Name){return ($job.PSObject.Properties[$Name] -and $job.$Name)}
# Manufacturer and trial apps chosen in Freshkit. The uninstall entry is read again here and must still match.
function Remove-FreshkitOemApp($Item){
    if($Item.Kind -eq 'appx'){
        $name=[string]$Item.Target
        if($name -notmatch '\A[A-Za-z0-9][A-Za-z0-9.-]{0,99}\z'){throw 'Invalid package name.'}
        $installed=@(Get-AppxPackage -Name $name -ErrorAction SilentlyContinue)
        foreach($p in $installed){Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop}
        $provisioned=@(Get-AppxProvisionedPackage -Online|Where-Object {$_.DisplayName -eq $name})
        foreach($p in $provisioned){Remove-AppxProvisionedPackage -Online -PackageName $p.PackageName -ErrorAction Stop|Out-Null}
        Write-Host ('Removed '+$Item.Name+' ('+$installed.Count+' installed, '+$provisioned.Count+' provisioned)');return
    }
    $parts=([string]$Item.Target).Split('|')
    if($parts.Count -ne 3 -or $parts[2] -match '[\\/]' -or -not $parts[2]){throw 'Invalid uninstall entry.'}
    $hive=switch($parts[0]){'LocalMachine' {'HKLM'} 'CurrentUser' {'HKCU'} default {throw 'Invalid uninstall entry.'}}
    $base=if($hive -eq 'HKLM' -and $parts[1] -eq 'Registry32'){'SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'}else{'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'}
    $key=Get-ItemProperty -LiteralPath ($hive+':\'+$base+'\'+$parts[2]) -ErrorAction SilentlyContinue
    if(-not $key){Write-Host ($Item.Name+' is no longer installed.');return}
    if([string]$key.DisplayName -ne [string]$Item.Name){throw 'The uninstall entry changed since Freshkit detected it.'}
    $uninstall=[string]$key.UninstallString
    if($uninstall -match '(?i)msiexec(\.exe)?"?\s+/[IX]\s*(\{[0-9A-F-]{36}\})'){$p=Start-Process -FilePath 'msiexec.exe' -ArgumentList @('/x',$Matches[2],'/qn','/norestart') -Wait -PassThru;$code=$p.ExitCode}
    elseif($key.PSObject.Properties['QuietUninstallString'] -and $key.QuietUninstallString){$p=Start-Process -FilePath 'cmd.exe' -ArgumentList @('/d','/c',[string]$key.QuietUninstallString) -Wait -PassThru -WindowStyle Hidden;$code=$p.ExitCode}
    else{throw 'No silent uninstall is registered; remove it in Settings > Apps.'}
    if($code -notin @(0,1605,1614,1641,3010)){throw ('the uninstaller returned '+$code)}
    Write-Host ('Removed '+$Item.Name+$(if($code -in @(1641,3010)){' (finishes after a restart)'}else{''}))
}
$code=0
try{
    $identity=[Security.Principal.WindowsIdentity]::GetCurrent()
    try{
        if($job.ExpectedUserSid -ne $identity.User.Value){throw 'Run Freshkit from the same Windows account that will approve the administrator prompt. Using another account would apply user settings and installs to the wrong profile.'}
        $isAdmin=([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    }finally{$identity.Dispose()}
    if(-not $isAdmin){throw 'The Freshkit job must run as administrator.'}

    if(Has 'DriverKit'){
        Step 'Installing drivers from the offline kit'
        Invoke-FreshkitStep 'OfflineDrivers' {
            if(-not @(Get-ChildItem -LiteralPath $job.DriverKit -Filter *.inf -Recurse -File).Count){throw 'No driver INF files found in the selected kit.'}
            & (Join-Path $env:SystemRoot 'System32\pnputil.exe') /add-driver (Join-Path $job.DriverKit '*.inf') /subdirs /install 2>&1|ForEach-Object {Write-Host $_}
            Assert-FreshkitExit $LASTEXITCODE 'pnputil' -AllowReboot
        }
    }
    if(Has 'WifiKit'){
        Step 'Adding saved Wi-Fi networks from the offline kit'
        Invoke-FreshkitStep 'Wifi' {
            $files=@(Get-ChildItem -LiteralPath $job.WifiKit -Filter *.xml -File)
            if(-not $files.Count){throw 'No Wi-Fi profiles found in the selected kit.'}
            foreach($file in $files){
                & netsh.exe wlan add profile ('filename="'+$file.FullName+'"') user=current 2>&1|ForEach-Object {Write-Host $_}
                Assert-FreshkitExit $LASTEXITCODE 'netsh Wi-Fi import'
            }
        }
    }
    # Freshkit's own gaming tweaks travel with the Win11Debloat switches as -Freshkit...; apply them here instead.
    $gamingTweaks=@();$vendorArgs=@()
    if(Has 'DebloatRoot'){
        foreach($arg in @($job.DebloatArgs)){if([string]$arg -match '^-(Freshkit[A-Za-z]+)$'){$gamingTweaks+=$Matches[1]}else{$vendorArgs+=$arg}}
    }
    $vendorWork=@($vendorArgs|Where-Object {$_ -ne '-CreateRestorePoint'})
    if($gamingTweaks.Count -and -not $vendorWork.Count -and $vendorArgs -contains '-CreateRestorePoint'){
        try{Checkpoint-Computer -Description 'Freshkit: before gaming tweaks' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop;Write-Host 'Restore point created.'}
        catch{Write-Host ('Restore point not created: '+$_.Exception.Message)}
    }
    if($gamingTweaks.Count){
        Step 'Applying gaming tweaks'
        . (Join-Path $PSScriptRoot 'GamingTweaks.ps1')
        Invoke-FreshkitStep 'Tweaks' {
            $failed=@()
            foreach($id in $gamingTweaks){try{Set-FreshkitGamingTweak $id}catch{Write-Host ('Could not apply '+$id+': '+$_.Exception.Message);$failed+=$id}}
            if($failed.Count){throw ('Gaming tweaks not applied: '+($failed -join ', '))}
        }
    }
    if((Has 'DebloatRoot') -and $vendorWork.Count){
        Step 'Applying Windows tweaks (Win11Debloat)'
        # No undo backups, and no %LOCALAPPDATA%\Win11Debloat left behind (unless it was already there).
        $w11dData=Join-Path $env:LOCALAPPDATA 'Win11Debloat';$w11dExisted=Test-Path -LiteralPath $w11dData
        $arguments=@('-NoProfile','-ExecutionPolicy','Bypass','-File',(Join-Path $job.DebloatRoot 'Win11Debloat.ps1'),'-Silent','-SkipRegistryBackup','-LogPath',$job.LogDir)+@($vendorArgs)
        Write-Host ('Win11Debloat '+((@($vendorArgs)) -join ' '))
        try {
            Invoke-FreshkitStep 'Tweaks' {
                & (Join-Path $PSHOME 'powershell.exe') @arguments 2>&1|ForEach-Object {$t=([string]$_).TrimEnd();if($t){Write-Host $t}}
                Assert-FreshkitExit $LASTEXITCODE 'Win11Debloat'
            }
        } finally {
            if(-not $w11dExisted -and (Test-Path -LiteralPath $w11dData)){Remove-Item -LiteralPath $w11dData -Recurse -Force -ErrorAction SilentlyContinue}
        }
    }
    if(Has 'OemRemovals'){
        Step 'Removing manufacturer and trial apps'
        Invoke-FreshkitStep 'Tweaks' {
            if((Has 'OemRestorePoint') -and -not (Has 'DebloatRoot')){
                try{Checkpoint-Computer -Description 'Freshkit: before removing manufacturer apps' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop;Write-Host 'Restore point created.'}
                catch{Write-Host ('Restore point not created: '+$_.Exception.Message)}
            }
            # One app that won't uninstall must not stop drivers and apps from installing: report it and carry on.
            foreach($item in @($job.OemRemovals)){
                try{Remove-FreshkitOemApp $item}catch{Write-Host ('Could not remove '+$item.Name+': '+$_.Exception.Message)}
            }
        }
    }
    if(Has 'Action'){
        $label=switch($job.Action){'Install' {'Installing Chocolatey, drivers and apps'} 'Drivers' {'Installing matching drivers'} 'Bootstrap' {'Installing / updating Chocolatey'} 'Resume' {'Continuing the saved installation'} default {$job.Action}}
        Step $label
        $params=@{Action=$job.Action;EngineDir=$job.EngineDir;ListPath=$job.ListPath;LogDir=$job.LogDir;IncludeDisabled=$true;Ui=$true}
        if(Has 'Apps'){$params.Apps=$job.Apps}
        if(Has 'Upgrade'){$params.Upgrade=$true}
        if(Has 'SkipDrivers'){$params.SkipDrivers=$true}
        if(Has 'RunId'){$params.RunId=$job.RunId}
        if(Has 'DriverIds'){$params.DriverIds=$job.DriverIds}
        if(Has 'AppKit'){$params.AppKit=$job.AppKit}
        if(Has 'SelfPath'){$params.SelfPath=$job.SelfPath}
        $global:LASTEXITCODE=0
        & $job.RunnerPath @params
        $code=[int]$global:LASTEXITCODE
    }
    if((Has 'StartupRules') -and $code -in @(0,3010)){
        # From a PC copy: apps that didn't start with Windows before the reinstall shouldn't start now either.
        Step 'Matching startup apps to your old PC'
        try{
            . (Join-Path $PSScriptRoot 'Startup.ps1')
            $off=@(Disable-FreshkitStartupFor @($job.StartupRules))
            if(-not $off.Count){Write-Host 'No new startup entries needed switching off. Apps that add one the first time they run can be switched off in Tweaks > Quick select > Startup apps.'}
        }catch{Write-Host ('Startup apps could not be checked: '+$_.Exception.Message)}
    }
    Step ('Finished (exit code '+$code+')')
}catch{
    Write-Host ('ERROR: '+$_.Exception.Message)
    $code=1
}finally{
    try{Stop-Transcript|Out-Null}catch{}
}
exit $code
