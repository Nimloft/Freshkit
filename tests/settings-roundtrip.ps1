$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$scratch=Join-Path $root ('obj\settings-test-'+[guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($scratch)|Out-Null
try{
    $engine=Join-Path $scratch 'engine';Copy-Item -LiteralPath (Join-Path $root 'src\payload') -Destination $engine -Recurse
    $list=Join-Path $scratch 'list.txt'
    @'
::BEGIN_PACKAGES
::PACKAGE steam|Steam|
::END_PACKAGES
::BEGIN_CONFIG
::CONFIG mpv|mpv|APPDATA|mpv
::CONFIG lghub|Logitech G HUB|LOCALAPPDATA|LGHUB\settings.db
::CONFIG lghub|Logitech G HUB|APPDATA|lghub
::END_CONFIG
'@|Set-Content -LiteralPath $list
    $hostPath=Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $output=& $hostPath -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $root 'src\Runner.ps1') -Action SettingsList -EngineDir $engine -ListPath $list -Capture 2>&1
    if($LASTEXITCODE){throw ($output -join "`n")}
    $profiles=(Get-Content (Join-Path $engine 'Settings.Profiles.json') -Raw|ConvertFrom-Json).profiles
    foreach($id in @('lghub','afterclip','sleekmeeter','mpv')){if($id -notin $profiles.id){throw "Legacy list hid built-in profile: $id"}}
    $ghub=@($profiles|Where-Object id -eq 'lghub')[0]
    if(@($ghub.rules|Where-Object root -eq 'PROGRAMDATA').Count -ne 1){throw 'Old G HUB list lines replaced the improved built-in G HUB profile'}
    Import-Module (Join-Path $engine 'Settings.Core.psm1') -Force -DisableNameChecking
    $profile=@($profiles|Where-Object id -eq 'mpv')
    # Isolate from apps open on this PC: the real mpv may be running, and backups skip running apps.
    $profile[0].processes=@('freshkit-roundtrip-fixture')
    $source=Join-Path $scratch 'source';$dest=Join-Path $scratch 'restored'
    [IO.Directory]::CreateDirectory((Join-Path $source 'mpv\cache'))|Out-Null
    [IO.Directory]::CreateDirectory($dest)|Out-Null
    [IO.File]::WriteAllText((Join-Path $source 'mpv\mpv.conf'),'test-setting=yes')
    [IO.File]::WriteAllText((Join-Path $source 'mpv\cache\ignored.bin'),'ignored')
    $zip=Join-Path $scratch 'backup.zip'
    $installed=@{mpv=[pscustomobject]@{Installed=$true;Version='1.0'}}
    $backup=New-SettingsBackup $profile $zip -Roots @{APPDATA=$source} -InstalledState $installed -Confirm:$false
    if($backup.FileCount -ne 1){throw 'Backup did not apply mpv exclusions'}
    $restore=Restore-SettingsBackup $profile $zip -Roots @{APPDATA=$dest} -InstalledState $installed -Confirm:$false
    if($restore.Results[0].Status -ne 'Restored'){throw 'Restore failed'}
    if([IO.File]::ReadAllText((Join-Path $dest 'mpv\mpv.conf')) -ne 'test-setting=yes'){throw 'Settings round trip changed contents'}
    if(Test-Path (Join-Path $dest 'mpv\cache')){throw 'Excluded cache restored'}
    $skipList=Join-Path $scratch 'skip-list.txt'
    @'
::BEGIN_PACKAGES
::PACKAGE steam|Steam|
::END_PACKAGES
::BEGIN_CONFIG
::CONFIG fixture-skip|Always running fixture|APPDATA|freshkit-fixture|powershell
::END_CONFIG
'@|Set-Content -LiteralPath $skipList
    $report=Join-Path $scratch 'skip-report.json'
    $skipArchive=Join-Path $scratch 'skipped.zip'
    $ErrorActionPreference='Continue'
    $skipOutput=& $hostPath -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $root 'src\Runner.ps1') -Action Backup -EngineDir $engine -ListPath $skipList -Profiles fixture-skip -ArchivePath $skipArchive -BackupResult $report -Capture 2>&1
    $skipExit=$LASTEXITCODE
    $ErrorActionPreference='Stop'
    if($skipExit -eq 0 -or (Test-Path -LiteralPath $skipArchive) -or -not (Test-Path -LiteralPath $report)){throw ('All-running backup did not report skipped apps without creating an archive: '+($skipOutput -join "`n"))}
    if((Get-Content -LiteralPath $report -Raw|ConvertFrom-Json).Skipped -notcontains 'fixture-skip'){throw 'Skip result did not retain the profile ID'}
    Write-Host 'PASS settings round trip and structured skip result through the portable runner'
}finally{
    # Test-generated directory, resolved under workspace obj before recursive cleanup.
    $resolved=[IO.Path]::GetFullPath($scratch)
    $allowed=[IO.Path]::GetFullPath((Join-Path $root 'obj'))+'\'
    if(-not $resolved.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected test cleanup path'}
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
