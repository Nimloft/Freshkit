#requires -Version 5.1
# Freshkit: build the offline kit next to Freshkit.exe (elevated).
# Saves this PC's drivers (network only, or all third-party drivers) and optionally Wi-Fi networks,
# so a freshly installed Windows can get online before anything is downloaded.
param([Parameter(Mandatory=$true)][string]$KitDir,[string]$LogFile='',[ValidateSet('Network','All')][string]$Mode='Network',[switch]$Wifi,[string]$Apps='',
      [string]$InspectSelection='')
$ErrorActionPreference='Stop'
if($InspectSelection){
    Import-Module (Join-Path $PSScriptRoot 'Install-Chocolatey.Core.psm1') -Force -DisableNameChecking
    $selection=ConvertFrom-Json ([IO.File]::ReadAllText($InspectSelection))
    $result=@{}
    foreach($app in @($selection)){
        if($app.Id -notmatch '\A[A-Za-z0-9][A-Za-z0-9.+_-]*\z'){continue}
        $path=Join-Path $KitDir ('Apps\'+$app.Id)
        try{$result[$app.Id]=Get-SetupKitReadiness $path $app.Parameters $app.Id}
        catch{$result[$app.Id]='Installer could not be checked'}
    }
    $result|ConvertTo-Json -Compress
    return
}
if($LogFile){try{[IO.Directory]::CreateDirectory((Split-Path -Parent $LogFile))|Out-Null;Start-Transcript -LiteralPath $LogFile -Append|Out-Null}catch{}}
$code=0
try{
    $stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
    $driverDir=Join-Path $KitDir ('Drivers\'+$env:COMPUTERNAME+'-'+$stamp)
    [IO.Directory]::CreateDirectory($driverDir)|Out-Null
    Write-Host '==> Exporting drivers'
    if($Mode -eq 'All'){
        Export-WindowsDriver -Online -Destination $driverDir|Select-Object ClassName,ProviderName,Version,OriginalFileName|Format-Table -AutoSize|Out-String -Width 220|Write-Host
    }else{
        $net=@(Get-WindowsDriver -Online|Where-Object {$_.ClassName -eq 'Net'})
        if(-not $net.Count){Write-Host 'No third-party network drivers found (Windows inbox drivers are already on every install).'}
        foreach($d in $net){
            Write-Host ('{0}  {1}  {2}' -f $d.ProviderName,$d.Version,$d.OriginalFileName)
            $target=Join-Path $driverDir ([IO.Path]::GetFileNameWithoutExtension($d.Driver))
            [IO.Directory]::CreateDirectory($target)|Out-Null
            & (Join-Path $env:SystemRoot 'System32\pnputil.exe') /export-driver $d.Driver $target|Out-Null
            if($LASTEXITCODE -ne 0){throw "Driver export failed (exit code $LASTEXITCODE)."}
        }
    }
    if($Wifi){
        Write-Host '';Write-Host '==> Saving Wi-Fi networks (passwords in plain text)'
        $wifiDir=Join-Path $KitDir 'WiFi';[IO.Directory]::CreateDirectory($wifiDir)|Out-Null
        & netsh.exe wlan export profile ('folder="'+$wifiDir+'"') key=clear 2>&1|ForEach-Object {Write-Host $_}
        if($LASTEXITCODE -ne 0){throw "Wi-Fi export failed (exit code $LASTEXITCODE)."}
    }
    if($Apps){
        # winget download saves each installer with its manifest, so setup can install it without internet.
        Write-Host '';Write-Host '==> Downloading app installers (winget)'
        $winget=(Get-Command winget.exe -CommandType Application -ErrorAction SilentlyContinue|Select-Object -First 1).Source
        if(-not $winget -and $env:LOCALAPPDATA){$candidate=Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\winget.exe';if(Test-Path -LiteralPath $candidate){$winget=$candidate}}
        if(-not $winget){Write-Host 'winget is not available on this PC, so app installers were not downloaded.'}
        else{
            $saved=0;$skipped=@()
            foreach($id in @($Apps -split ','|ForEach-Object {$_.Trim()}|Where-Object {$_})){
                # Store apps can't be downloaded for offline use; they install online.
                if($id -notmatch '\A[A-Za-z0-9][A-Za-z0-9.+_-]*\z' -or $id -cmatch '\A(?:9[A-Z0-9]{11}|XP[A-Z0-9]{12})\z'){$skipped+=$id;continue}
                $dir=Join-Path $KitDir ('Apps\'+$id)
                if(Test-Path -LiteralPath $dir){Remove-Item -LiteralPath $dir -Recurse -Force}
                [IO.Directory]::CreateDirectory($dir)|Out-Null
                Write-Host ('-- '+$id)
                & $winget download --id $id --exact --source winget --download-directory $dir --skip-dependencies --accept-package-agreements --accept-source-agreements --disable-interactivity 2>&1|ForEach-Object {$s=([string]$_).TrimEnd();if($s.Trim() -and $s -notmatch '^[\s\-\\|/]+$'){Write-Host $s}}
                if($LASTEXITCODE -eq 0 -and @(Get-ChildItem -LiteralPath $dir -File -Filter *.yaml).Count){$saved++}
                else{$skipped+=$id;Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue}
            }
            Write-Host ('Saved '+$saved+' app installer(s).'+$(if($skipped.Count){' Setup installs these online: '+($skipped -join ', ')}else{''}))
        }
    }
    $readme=@"
Freshkit offline kit
====================
Created $(Get-Date -Format 'yyyy-MM-dd HH:mm') on $env:COMPUTERNAME.

Drivers\   Driver packages exported from that PC ($Mode drivers). Freshkit installs them first
           on a fresh Windows install (Drivers page, or the 'offline kit' step of an install).
Apps\      App installers downloaded with winget, if you chose to include them. Setup installs
           these from the kit and falls back to downloading them when one doesn't work.
WiFi\      Saved Wi-Fi networks, if you chose to include them. These files contain the
           Wi-Fi passwords in plain text: keep this USB stick private.
"@
    Set-Content -LiteralPath (Join-Path $KitDir 'README.txt') -Value $readme -Encoding UTF8
    $size=(Get-ChildItem -LiteralPath $KitDir -Recurse -File|Measure-Object Length -Sum).Sum
    Write-Host '';Write-Host ('==> Kit saved to '+$KitDir+' ('+[math]::Round($size/1MB,1)+' MB)')
}catch{Write-Host ('ERROR: '+$_.Exception.Message);$code=1}
try{Stop-Transcript|Out-Null}catch{}
exit $code
