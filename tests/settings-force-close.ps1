$ErrorActionPreference='Stop'
# Settings engine: force-closing apps for a backup or restore, mirror (replace) rules, earlier rules (legacyRules) and
# ProgramData files that need administrator approval. Everything runs in a scratch folder with a throwaway process.
$root=Split-Path -Parent $PSScriptRoot
$scratch=Join-Path $root ('obj\settings-close-test-'+[guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($scratch)|Out-Null
$fixture=$null;$locked=$null
function Assert-True($Condition,[string]$Message){if(-not $Condition){throw "FAIL: $Message"};Write-Host "ok  $Message"}
try{
    Import-Module (Join-Path $root 'src\payload\Settings.Core.psm1') -Force -DisableNameChecking
    # A throwaway app: a renamed copy of ping waiting on the loopback address.
    $exe=Join-Path $scratch 'freshkit-fixture-app.exe'
    Copy-Item -LiteralPath (Join-Path $env:WINDIR 'System32\PING.EXE') -Destination $exe
    $fixture=Start-Process -FilePath $exe -ArgumentList '-n','600','127.0.0.1' -WindowStyle Hidden -PassThru
    Start-Sleep -Milliseconds 300
    $source=Join-Path $scratch 'source'
    $app=Join-Path $source 'Fixture'
    [IO.Directory]::CreateDirectory((Join-Path $app 'cache'))|Out-Null
    [IO.File]::WriteAllText((Join-Path $app 'settings.json'),'{"theme":"dark"}')
    [IO.File]::WriteAllText((Join-Path $app 'cache\big.bin'),'cache')
    $profile=[pscustomobject]@{id='fixture';name='Fixture app';processes=@('freshkit-fixture-app');rules=@([pscustomobject]@{root='APPDATA';path='Fixture';replace=$true});exclude=@('cache')}
    $installed=@{fixture=[pscustomobject]@{Installed=$true;Version='1.0'}}

    # Without -ForceClose a running app is skipped.
    $ErrorActionPreference='Continue'
    $skipped=$null;try{$skipped=New-SettingsBackup @($profile) (Join-Path $scratch 'skipped.zip') -Roots @{APPDATA=$source} -InstalledState $installed -Confirm:$false 3>$null}catch{$skipped=$_}
    $ErrorActionPreference='Stop'
    Assert-True ($skipped -is [Management.Automation.ErrorRecord] -and -not $fixture.HasExited) 'A running app is skipped, not closed, without -ForceClose'
    # A preview never closes anything.
    $null=New-SettingsBackup @($profile) (Join-Path $scratch 'preview.zip') -Roots @{APPDATA=$source} -InstalledState $installed -ForceClose fixture -WhatIf 3>$null
    Assert-True (-not $fixture.HasExited) 'A preview (-WhatIf) never force-closes'
    # With -ForceClose it is closed and backed up.
    $zip=Join-Path $scratch 'backup.zip'
    $backup=New-SettingsBackup @($profile) $zip -Roots @{APPDATA=$source} -InstalledState $installed -ForceClose fixture -Confirm:$false
    Assert-True ($fixture.WaitForExit(5000)) 'The selected app is force-closed for the backup'
    Assert-True ($backup.FileCount -eq 1) 'The backup holds the settings file and leaves the excluded cache out'

    # Restore mirrors the folder: settings added since the backup go, excluded caches stay.
    $dest=Join-Path $scratch 'dest'
    [IO.Directory]::CreateDirectory((Join-Path $dest 'Fixture\cache'))|Out-Null
    [IO.Directory]::CreateDirectory((Join-Path $dest 'Fixture\profiles'))|Out-Null
    [IO.File]::WriteAllText((Join-Path $dest 'Fixture\settings.json'),'{"theme":"light"}')
    [IO.File]::WriteAllText((Join-Path $dest 'Fixture\profiles\added-later.json'),'{}')
    [IO.File]::WriteAllText((Join-Path $dest 'Fixture\cache\keep.bin'),'cache')
    $fixture=Start-Process -FilePath $exe -ArgumentList '-n','600','127.0.0.1' -WindowStyle Hidden -PassThru
    Start-Sleep -Milliseconds 300
    $result=Restore-SettingsBackup @($profile) $zip -Roots @{APPDATA=$dest} -InstalledState $installed -ForceClose fixture -SafetyArchivePath (Join-Path $scratch 'safety.zip') -Confirm:$false
    $row=$result.Results[0]
    Assert-True ($fixture.WaitForExit(5000) -and $row.Status -eq 'Restored') 'Restore force-closes the app and restores'
    Assert-True ([IO.File]::ReadAllText((Join-Path $dest 'Fixture\settings.json')) -eq '{"theme":"dark"}') 'Restored settings match the backup'
    Assert-True (-not (Test-Path (Join-Path $dest 'Fixture\profiles\added-later.json')) -and $row.Removed -eq 1) 'Mirror rules remove settings the backup does not have'
    Assert-True (Test-Path (Join-Path $dest 'Fixture\cache\keep.bin')) 'Mirror rules leave excluded caches alone'
    $safety=Read-SettingsArchive (Join-Path $scratch 'safety.zip') @($profile)
    Assert-True (@($safety.Files).Count -eq 2) 'The safety ZIP kept both files that were there before the restore'
    # Running apps that aren't in -ForceClose are still reported, not closed.
    $fixture=Start-Process -FilePath $exe -ArgumentList '-n','600','127.0.0.1' -WindowStyle Hidden -PassThru
    Start-Sleep -Milliseconds 300
    $result=Restore-SettingsBackup @($profile) $zip -Roots @{APPDATA=$dest} -InstalledState $installed -Confirm:$false
    Assert-True ($result.Results[0].Status -eq 'AppRunning' -and -not $fixture.HasExited) 'Without -ForceClose a running app is left open and reported'
    $fixture.Kill();$null=$fixture.WaitForExit(5000)

    # An archive made with a profile's earlier rules still restores after the profile changed.
    $old=[pscustomobject]@{id='fixture';name='Fixture app';processes=@();rules=@([pscustomobject]@{root='APPDATA';path='Fixture\settings.json'});exclude=@()}
    $oldZip=Join-Path $scratch 'old.zip'
    $null=New-SettingsBackup @($old) $oldZip -Roots @{APPDATA=$source} -InstalledState $installed -Confirm:$false
    $new=[pscustomobject]@{id='fixture';name='Fixture app';processes=@();rules=@([pscustomobject]@{root='APPDATA';path='Fixture';replace=$true});legacyRules=@([pscustomobject]@{root='APPDATA';path='Fixture\settings.json'});exclude=@('cache')}
    $rejected=$false;try{$null=Read-SettingsArchive $oldZip @([pscustomobject]@{id='fixture';name='Fixture app';processes=@();rules=$new.rules;exclude=@()})}catch{$rejected=$true}
    Assert-True $rejected 'Without legacyRules an old archive is rejected'
    [IO.File]::WriteAllText((Join-Path $dest 'Fixture\settings.json'),'changed')
    [IO.File]::WriteAllText((Join-Path $dest 'Fixture\other.json'),'kept')
    $result=Restore-SettingsBackup @($new) $oldZip -Roots @{APPDATA=$dest} -InstalledState $installed -SafetyArchivePath (Join-Path $scratch 'safety2.zip') -Confirm:$false
    Assert-True ($result.Results[0].Status -eq 'Restored' -and [IO.File]::ReadAllText((Join-Path $dest 'Fixture\settings.json')) -eq '{"theme":"dark"}') 'An archive with earlier rules restores through legacyRules'
    Assert-True (Test-Path (Join-Path $dest 'Fixture\other.json')) 'An old archive without the mirrored folder removes nothing'

    # ProgramData: only known app folders, and files that can't be written go through one approved copy.
    $bad=Join-Path $scratch 'bad-profiles.json'
    @{schemaVersion=1;profiles=@(@{id='bad';name='Bad';processes=@();rules=@(@{root='PROGRAMDATA';path='Microsoft'});exclude=@()})}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $bad
    $rejected=$false;try{$null=Get-SettingsProfiles $bad}catch{$rejected=$true}
    Assert-True $rejected 'ProgramData rules outside the known app folders are rejected'
    $ghub=@(Get-SettingsProfiles (Join-Path $root 'src\payload\Settings.Profiles.json') -Ids lghub)[0]
    Assert-True (@($ghub.rules|Where-Object root -eq 'PROGRAMDATA').Count -eq 1 -and @($ghub.legacyRules).Count -eq 4 -and @($ghub.rules|Where-Object {$_.PSObject.Properties['replace']}).Count -eq 3) 'G HUB backs up all four folders and still restores older backups'
    $pdSource=Join-Path $scratch 'pd-source';$pdDest=Join-Path $scratch 'pd-dest'
    [IO.Directory]::CreateDirectory((Join-Path $pdSource 'LGHUB\builds'))|Out-Null
    [IO.Directory]::CreateDirectory((Join-Path $pdDest 'LGHUB'))|Out-Null
    [IO.File]::WriteAllText((Join-Path $pdSource 'LGHUB\settings.json'),'{"x":1}')
    [IO.File]::WriteAllText((Join-Path $pdSource 'LGHUB\builds\huge.bin'),'build')
    $pd=[pscustomobject]@{id='pdfixture';name='PD fixture';processes=@();rules=@([pscustomobject]@{root='PROGRAMDATA';path='LGHUB'});exclude=@('builds')}
    $pdInstalled=@{pdfixture=[pscustomobject]@{Installed=$true;Version='1'}}
    $pdZip=Join-Path $scratch 'pd.zip'
    $pdBackup=New-SettingsBackup @($pd) $pdZip -Roots @{PROGRAMDATA=$pdSource} -InstalledState $pdInstalled -Confirm:$false
    Assert-True ($pdBackup.FileCount -eq 1) 'ProgramData backups leave downloaded builds out'
    # Deny this user writing into the destination, as ProgramData\LGHUB does for standard users.
    $locked=Join-Path $pdDest 'LGHUB'
    $user=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $null=& icacls $locked /deny "*$($user):(WD,AD)"
    $script:copied=@()
    $copy={param($Items,$Base);$script:copied=@($Items);foreach($item in $Items){if(-not (Test-Path -LiteralPath $item.Source)){return $false}};return $true}
    $result=Restore-SettingsBackup @($pd) $pdZip -Roots @{PROGRAMDATA=$pdDest} -InstalledState $pdInstalled -SafetyArchivePath (Join-Path $scratch 'pd-safety.zip') -ElevatedCopy $copy -Confirm:$false
    Assert-True ($result.Results[0].Status -eq 'Restored' -and $result.Results[0].Files -eq 1 -and $script:copied.Count -eq 1 -and $script:copied[0].Target -eq (Join-Path $locked 'settings.json')) 'Files ProgramData refuses are handed to one approved copy'
    $declined={param($Items,$Base);return 'administrator approval was declined'}
    $result=Restore-SettingsBackup @($pd) $pdZip -Roots @{PROGRAMDATA=$pdDest} -InstalledState $pdInstalled -SafetyArchivePath (Join-Path $scratch 'pd-safety2.zip') -ElevatedCopy $declined -Confirm:$false
    Assert-True ($result.Results[0].Files -eq 0 -and $result.Results[0].Detail -match 'not restored: administrator approval was declined') 'A declined approval is reported on the app'
    # The script the approved (elevated) copy runs parses, and refuses targets outside ProgramData's app folders.
    # It is run here without elevation and only ever pointed at the scratch folder.
    $list=Join-Path $scratch 'items.json'
    $staged=Join-Path $scratch 'staged.bin';[IO.File]::WriteAllText($staged,'x')
    ConvertTo-Json -InputObject @([pscustomobject]@{Source=$staged;Target=(Join-Path $scratch 'LGHUB\settings.json');SHA256=(Get-FileHash $staged -Algorithm SHA256).Hash}) -Depth 3|Set-Content -LiteralPath $list -Encoding UTF8
    $text=Get-SettingsElevatedCopyScript $list
    $errors=$null;$null=[Management.Automation.Language.Parser]::ParseInput($text,[ref]$null,[ref]$errors)
    Assert-True (-not @($errors).Count) 'The approved-copy script parses'
    $ErrorActionPreference='Continue';$null=& (Join-Path $PSHOME 'powershell.exe') -NoProfile -NonInteractive -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($text))) 2>$null;$ErrorActionPreference='Stop'
    Assert-True ($LASTEXITCODE -eq 3 -and -not (Test-Path (Join-Path $scratch 'LGHUB\settings.json'))) 'The approved copy refuses targets outside ProgramData'
    Assert-True ((Get-Content -LiteralPath (Join-Path $scratch 'error.txt') -Raw) -match 'outside ProgramData') 'The approved copy writes down why it stopped'
    # Several files (a JSON array, which Windows PowerShell's ConvertFrom-Json returns as one object). The staged files
    # don't match their hashes, so the script stops at the hash check before copying anything, even as administrator.
    Remove-Item -LiteralPath (Join-Path $scratch 'error.txt')
    $pdRoot=[Environment]::GetFolderPath('CommonApplicationData')
    ConvertTo-Json -InputObject @(
        [pscustomobject]@{Source=$staged;Target=(Join-Path $pdRoot 'LGHUB\freshkit-test-a.json');SHA256=('0'*64)},
        [pscustomobject]@{Source=$staged;Target=(Join-Path $pdRoot 'LGHUB\freshkit-test-b.json');SHA256=('0'*64)}) -Depth 3|Set-Content -LiteralPath $list -Encoding UTF8
    $ErrorActionPreference='Continue';$null=& (Join-Path $PSHOME 'powershell.exe') -NoProfile -NonInteractive -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes((Get-SettingsElevatedCopyScript $list)))) 2>$null;$ErrorActionPreference='Stop'
    Assert-True ($LASTEXITCODE -eq 4 -and (Get-Content -LiteralPath (Join-Path $scratch 'error.txt') -Raw) -match 'staged file changed' -and -not (Test-Path (Join-Path $pdRoot 'LGHUB\freshkit-test-a.json'))) 'The approved copy reads a list of several files one by one'
    Write-Host 'PASS settings force-close, mirror, legacy and ProgramData rules'
}finally{
    if($fixture -and -not $fixture.HasExited){try{$fixture.Kill()}catch{}}
    if($locked){$user=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;$null=& icacls $locked /remove:d "*$user"}
    $resolved=[IO.Path]::GetFullPath($scratch)
    $allowed=[IO.Path]::GetFullPath((Join-Path $root 'obj'))+'\'
    if(-not $resolved.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected test cleanup path'}
    Start-Sleep -Milliseconds 200
    Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
}
