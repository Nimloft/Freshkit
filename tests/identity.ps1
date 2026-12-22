$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $root 'src/payload/Install-Chocolatey.Core.psm1') -Force -DisableNameChecking
$normalised=& (Get-Module 'Install-Chocolatey.Core') { ConvertTo-SetupNameKey 'Foo (Install) x64 1.2.3' }
if($normalised -ne 'foo'){throw 'PowerShell identity normalization differs from the C# snapshot'}
$record=[pscustomobject]@{RegistryPath='LocalMachine|Registry64|Afterclip';Name='Afterclip';Version='1.4.0';Publisher='Afterclip';InstallLocation='C:\Apps\Afterclip';UninstallString='uninstall.exe';Repository='Nimloft/Afterclip';Fingerprint='ABC'}
$result=Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'Nimloft/Afterclip' -Records @($record) -Links @{}
if(-not $result.Installed -or $result.Version -ne '1.4.0'){throw 'Repository evidence failed for an older release'}
if((Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'panzergen/AfterClip' -Records @($record) -Links @{}).Installed){throw 'Unrelated repository was attributed by name'}
$record.Repository=''
if((Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'Nimloft/Afterclip' -Records @($record) -Links @{}).Installed){throw 'A name alone authorised an update'}
if(-not (Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'Nimloft/Afterclip' -Records @($record) -Links @{ABC='Nimloft/Afterclip'}).Installed){throw 'An explicit association was ignored'}
$record.Repository='other/Afterclip'
if((Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'Nimloft/Afterclip' -Records @($record) -Links @{ABC='Nimloft/Afterclip'}).Installed){throw 'A stale association overrode repository metadata'}
# Afterclip and SleekMeeter moved to Nimloft: saved links and uninstall entries with the old owner still count.
$record.Repository=''
if(-not (Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'Nimloft/Afterclip' -Records @($record) -Links @{ABC='minimalhandle/Afterclip'}).Installed){throw 'A saved link from before the move to Nimloft was ignored'}
$record.Repository='minimalhandle/Afterclip'
if(-not (Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'Nimloft/Afterclip' -Records @($record) -Links @{}).Installed){throw 'Repository evidence from before the move to Nimloft was ignored'}
$record.Repository='minimalhandle/Other'
if((Test-SetupGitHubInstalled -Name 'Afterclip' -Repo 'Nimloft/Afterclip' -Records @($record) -Links @{}).Installed){throw 'An unrelated repository of the old owner was treated as moved'}
# Upgrade mode: a missing GitHub app is installed; only an unconfirmed name-only match is refused.
# Stubs replace the registry scan and the GitHub API inside the module (no network, no installs).
$module=Get-Module 'Install-Chocolatey.Core'
. $module { $script:fakeInstalled=$null; function Test-SetupGitHubInstalled { param($Name,$Repo) $script:fakeInstalled }; function Get-SetupGitHubRelease { param($Repo) throw 'REACHED-RELEASE' } }
$app=[pscustomobject]@{name='Afterclip';githubRepo='Nimloft/Afterclip';upgrade=$true}
$outcome={ param($state) . $module { param($s,$a) $script:fakeInstalled=$s; try{ Invoke-SetupGitHubApp $a; 'returned' }catch{ $_.Exception.Message } } $state $app }
$missing=& $outcome ([pscustomobject]@{Installed=$false;Version='';Possible=$false})
if($missing -ne 'REACHED-RELEASE'){throw "Upgrade mode refused to install a missing GitHub app: $missing"}
$lookalike=& $outcome ([pscustomobject]@{Installed=$false;Version='';Possible=$true})
if($lookalike -notlike 'Repository identity is not confirmed*'){throw "Upgrade mode updated an unconfirmed name-only match: $lookalike"}
Import-Module (Join-Path $root 'src/payload/Install-Chocolatey.Core.psm1') -Force -DisableNameChecking
Write-Host 'PASS PowerShell repository identity, old versions, namesakes, explicit associations and upgrade-mode installs'
