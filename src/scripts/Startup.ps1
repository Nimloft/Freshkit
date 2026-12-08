#requires -Version 5.1
# Freshkit: switch startup entries on or off the way Task Manager does (Explorer\StartupApproved).
# Entries themselves are never deleted, so every change can be undone in Task Manager > Startup apps.
#   -Changes <json file>  [{Scope,Name,Enabled}] chosen in Freshkit's Startup apps window (elevated: all-users entries)
#   -Rules <json file>    [{App,Folder}] apps that didn't start with Windows before a reinstall (run after setup)
param([string]$Changes='',[string]$Rules='',[string]$LogFile='')
$ErrorActionPreference='Stop'

function Get-FreshkitApprovedPath([string]$Scope){
    $base='\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\'
    switch($Scope){
        'HKCU' {'HKCU:'+$base+'Run'} 'HKLM' {'HKLM:'+$base+'Run'} 'HKLM32' {'HKLM:'+$base+'Run32'}
        'UserFolder' {'HKCU:'+$base+'StartupFolder'} 'CommonFolder' {'HKLM:'+$base+'StartupFolder'}
        default {throw "Unknown startup location: $Scope"}
    }
}
function Test-FreshkitApproved($Bytes){return ($null -eq $Bytes -or $Bytes.Length -eq 0 -or ($Bytes[0] -band 1) -eq 0)}
function Get-FreshkitStartupEntries {
    $entries=New-Object 'System.Collections.Generic.List[object]'
    $runs=@(@('HKCU','HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'),@('HKLM','HKLM:\Software\Microsoft\Windows\CurrentVersion\Run'),@('HKLM32','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'))
    foreach($run in $runs){
        $key=Get-Item -LiteralPath $run[1] -ErrorAction SilentlyContinue
        if(-not $key){continue}
        $approved=Get-ItemProperty -LiteralPath (Get-FreshkitApprovedPath $run[0]) -ErrorAction SilentlyContinue
        foreach($name in $key.GetValueNames()){
            if(-not $name){continue}
            $bytes=$null;if($approved -and $approved.PSObject.Properties[$name]){$bytes=$approved.$name}
            $entries.Add([pscustomobject]@{Scope=$run[0];Name=$name;Command=[string]$key.GetValue($name,'','DoNotExpandEnvironmentNames');Enabled=(Test-FreshkitApproved $bytes)})
        }
    }
    foreach($folder in @(@('UserFolder',[Environment]::GetFolderPath('Startup')),@('CommonFolder',[Environment]::GetFolderPath('CommonStartup')))){
        if(-not $folder[1] -or -not (Test-Path -LiteralPath $folder[1])){continue}
        $approved=Get-ItemProperty -LiteralPath (Get-FreshkitApprovedPath $folder[0]) -ErrorAction SilentlyContinue
        foreach($file in @(Get-ChildItem -LiteralPath $folder[1] -File -Force|Where-Object {$_.Name -ne 'desktop.ini'})){
            $bytes=$null;if($approved -and $approved.PSObject.Properties[$file.Name]){$bytes=$approved.($file.Name)}
            $entries.Add([pscustomobject]@{Scope=$folder[0];Name=$file.Name;Command=$file.FullName;Enabled=(Test-FreshkitApproved $bytes)})
        }
    }
    return $entries.ToArray()
}
function Set-FreshkitStartupEnabled([string]$Scope,[string]$Name,[bool]$Enabled){
    if(-not $Name -or $Name.Length -gt 260){throw 'Invalid startup entry name.'}
    $path=Get-FreshkitApprovedPath $Scope
    if(-not (Test-Path -LiteralPath $path)){New-Item -Path $path -Force|Out-Null}
    $data=New-Object byte[] 12
    $data[0]=if($Enabled){2}else{3}
    if(-not $Enabled){[Array]::Copy([BitConverter]::GetBytes([DateTime]::UtcNow.ToFileTimeUtc()),0,$data,4,8)}
    Set-ItemProperty -LiteralPath $path -Name $Name -Value $data -Type Binary
}
# Same rule as StartupApps.Token/Matches in Freshkit.
function ConvertTo-FreshkitStartupToken([string]$Name){
    $value=$Name -replace '\s+v?\d+(\.\d+)+.*$',''
    $value=$value.ToLowerInvariant() -replace '\([^)]*\)|\.lnk$|\.exe$',' '
    $value=$value -replace '\b(x64|x86|64-bit|32-bit|version)\b',' '
    return ($value -replace '[^a-z0-9]','')
}
function Test-FreshkitStartupMatch($Entry,[string]$App,[string]$Folder){
    $a=ConvertTo-FreshkitStartupToken $App;$n=ConvertTo-FreshkitStartupToken $Entry.Name
    if($a.Length -ge 4 -and $n.Length -ge 4 -and ($n.Contains($a) -or $a.Contains($n))){return $true}
    if($Folder -and $Folder -notmatch '[\\/:]'){
        $command=[Environment]::ExpandEnvironmentVariables([string]$Entry.Command).Replace('/','\')
        if($command.IndexOf('\'+$Folder+'\',[StringComparison]::OrdinalIgnoreCase) -ge 0){return $true}
    }
    return $false
}
function Disable-FreshkitStartupFor([object[]]$Rules,[object[]]$Entries=(Get-FreshkitStartupEntries),[scriptblock]$Setter={param($s,$n,$e) Set-FreshkitStartupEnabled $s $n $e}){
    $done=@()
    foreach($entry in @($Entries|Where-Object {$_.Enabled})){
        foreach($rule in @($Rules)){
            if(Test-FreshkitStartupMatch $entry ([string]$rule.App) ([string]$rule.Folder)){
                $null=& $Setter $entry.Scope $entry.Name $false
                Write-Host ('Startup turned off for '+$entry.Name+' ('+$rule.App+' did not start with Windows before).')
                $done+=$entry.Name;break
            }
        }
    }
    return $done
}

if($MyInvocation.InvocationName -ne '.'){
    if($LogFile){try{Start-Transcript -LiteralPath $LogFile -Append|Out-Null}catch{}}
    $code=0
    try{
        if($Changes){
            foreach($change in @(Get-Content -LiteralPath $Changes -Raw|ConvertFrom-Json)){
                Set-FreshkitStartupEnabled ([string]$change.Scope) ([string]$change.Name) ([bool]$change.Enabled)
                Write-Host ('Startup '+$(if($change.Enabled){'on'}else{'off'})+': '+$change.Name)
            }
        }
        if($Rules){$null=Disable-FreshkitStartupFor @(Get-Content -LiteralPath $Rules -Raw|ConvertFrom-Json)}
    }catch{Write-Host ('ERROR: '+$_.Exception.Message);$code=1}
    try{Stop-Transcript|Out-Null}catch{}
    exit $code
}
