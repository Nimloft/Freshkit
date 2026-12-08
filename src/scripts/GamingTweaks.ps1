#requires -Version 5.1
# Freshkit gaming tweaks that Win11Debloat doesn't provide.
# Get-FreshkitGamingState only reads (TweakState.ps1, AuditScan.ps1); Set-FreshkitGamingTweak runs in the elevated job.
$script:FreshkitHighPerformance='8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
$script:FreshkitUltimatePerformance='e9a42b02-d5df-448d-aa00-03f14749eb61'

function Read-FreshkitGamingValue {
    param([string]$Hive,[string]$Path,[string]$Name)
    $root=if($Hive -eq 'HKLM'){[Microsoft.Win32.Registry]::LocalMachine}else{[Microsoft.Win32.Registry]::CurrentUser}
    $key=$root.OpenSubKey($Path,$false)
    if($null -eq $key){return $null}
    try{return $key.GetValue($Name,$null)}finally{$key.Close()}
}

function Get-FreshkitGamingState {
    param(
        [scriptblock]$Reader={param($hive,$path,$name) Read-FreshkitGamingValue $hive $path $name},
        [scriptblock]$PowerScheme={ & (Join-Path $env:SystemRoot 'System32\powercfg.exe') /getactivescheme 2>$null }
    )
    $state=[ordered]@{FreshkitGameMode='Unknown';FreshkitGpuScheduling='Unknown';FreshkitHighPerformancePower='Unknown'}
    # Missing values stay Unknown: Windows' own default differs between builds and drivers.
    try{
        $value=& $Reader 'HKCU' 'Software\Microsoft\GameBar' 'AutoGameModeEnabled'
        if($value -is [int]){$state.FreshkitGameMode=if($value -eq 1){'Applied'}elseif($value -eq 0){'Not applied'}else{'Unknown'}}
    }catch{}
    try{
        $value=& $Reader 'HKLM' 'SYSTEM\CurrentControlSet\Control\GraphicsDrivers' 'HwSchMode'
        if($value -is [int]){$state.FreshkitGpuScheduling=if($value -eq 2){'Applied'}elseif($value -eq 1){'Not applied'}else{'Unknown'}}
    }catch{}
    try{
        $text=(@(& $PowerScheme)|ForEach-Object {[string]$_}) -join ' '
        if($text -match '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})'){
            $state.FreshkitHighPerformancePower=if($Matches[1] -in @($script:FreshkitHighPerformance,$script:FreshkitUltimatePerformance) -or $text -match '\((High performance|Ultimate Performance)\)'){'Applied'}else{'Not applied'}
        }
    }catch{}
    return $state
}

function Set-FreshkitGamingTweak {
    param([Parameter(Mandatory=$true)][string]$Id)
    switch($Id){
        'FreshkitGameMode' {
            $path='HKCU:\Software\Microsoft\GameBar'
            if(-not (Test-Path -LiteralPath $path)){New-Item -Path $path -Force|Out-Null}
            Set-ItemProperty -LiteralPath $path -Name 'AutoGameModeEnabled' -Value 1 -Type DWord
            Set-ItemProperty -LiteralPath $path -Name 'AllowAutoGameMode' -Value 1 -Type DWord
            Write-Host 'Game Mode turned on.'
        }
        'FreshkitGpuScheduling' {
            $path='HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers'
            if(-not (Test-Path -LiteralPath $path)){throw 'The graphics driver settings key is missing.'}
            Set-ItemProperty -LiteralPath $path -Name 'HwSchMode' -Value 2 -Type DWord
            Write-Host 'Hardware-accelerated GPU scheduling turned on. It takes effect after a restart (if the GPU and driver support it).'
        }
        'FreshkitHighPerformancePower' {
            $powercfg=Join-Path $env:SystemRoot 'System32\powercfg.exe'
            & $powercfg /setactive $script:FreshkitHighPerformance 2>&1|Out-Null
            if($LASTEXITCODE -ne 0){
                # Modern Standby PCs hide the plan: restore a copy of it, then activate that.
                $output=(@(& $powercfg -duplicatescheme $script:FreshkitHighPerformance 2>&1)|ForEach-Object {[string]$_}) -join ' '
                if($output -notmatch '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})'){throw 'Windows has no High performance power plan on this PC.'}
                & $powercfg /setactive $Matches[1] 2>&1|Out-Null
                if($LASTEXITCODE -ne 0){throw 'The High performance power plan could not be activated.'}
            }
            Write-Host 'High performance power plan activated.'
        }
        default {throw "Unknown gaming tweak: $Id"}
    }
}
