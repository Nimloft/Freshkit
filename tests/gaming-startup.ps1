# Gaming tweak detection and post-setup startup rules. Registry, power plans and startup entries are injected:
# nothing here reads or changes this PC.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'src/scripts/GamingTweaks.ps1')
. (Join-Path $root 'src/scripts/Startup.ps1')
function Assert-True($Condition, $Because) { if (-not $Condition) { throw "FAIL $Because" } }

# Gaming tweak state.
$values = @{ 'AutoGameModeEnabled' = 1; 'HwSchMode' = 2 }
$reader = { param($hive, $path, $name) if ($values.ContainsKey($name)) { [int]$values[$name] } else { $null } }
$high = { 'Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)' }
$balanced = { 'Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)' }
$state = Get-FreshkitGamingState -Reader $reader -PowerScheme $high
Assert-True ($state.FreshkitGameMode -eq 'Applied' -and $state.FreshkitGpuScheduling -eq 'Applied' -and $state.FreshkitHighPerformancePower -eq 'Applied') 'set values and the high performance plan read as applied'
$values = @{ 'AutoGameModeEnabled' = 0; 'HwSchMode' = 1 }
$state = Get-FreshkitGamingState -Reader $reader -PowerScheme $balanced
Assert-True ($state.FreshkitGameMode -eq 'Not applied' -and $state.FreshkitGpuScheduling -eq 'Not applied' -and $state.FreshkitHighPerformancePower -eq 'Not applied') 'off values and the balanced plan read as not applied'
$values = @{}
$state = Get-FreshkitGamingState -Reader $reader -PowerScheme { '' }
Assert-True ($state.FreshkitGameMode -eq 'Unknown' -and $state.FreshkitGpuScheduling -eq 'Unknown' -and $state.FreshkitHighPerformancePower -eq 'Unknown') 'missing evidence stays Unknown'
$state = Get-FreshkitGamingState -Reader { throw 'access denied' } -PowerScheme { throw 'no powercfg' }
Assert-True ($state.FreshkitGameMode -eq 'Unknown' -and $state.FreshkitHighPerformancePower -eq 'Unknown') 'read failures stay Unknown'
$values = @{ 'AutoGameModeEnabled' = 7 }
Assert-True ((Get-FreshkitGamingState -Reader $reader -PowerScheme $balanced).FreshkitGameMode -eq 'Unknown') 'unexpected values stay Unknown'

# Startup approval and matching (the same rules as StartupApps.cs).
Assert-True ((Test-FreshkitApproved $null) -and (Test-FreshkitApproved ([byte[]](2,0,0))) -and -not (Test-FreshkitApproved ([byte[]](3,0,0)))) 'approval bytes: even is on, odd is off'
Assert-True ((ConvertTo-FreshkitStartupToken 'Discord 1.0.9 (x64)') -eq 'discord') 'startup tokens drop versions and architecture'
$steam = [pscustomobject]@{ Scope = 'HKCU'; Name = 'Steam'; Command = '"C:\Program Files (x86)\Steam\steam.exe" -silent'; Enabled = $true }
$helper = [pscustomobject]@{ Scope = 'HKLM'; Name = 'Updater'; Command = '"C:\Apps\Tool Box\update.exe"'; Enabled = $true }
$off = [pscustomobject]@{ Scope = 'HKCU'; Name = 'Tool Box'; Command = 'x'; Enabled = $false }
$other = [pscustomobject]@{ Scope = 'HKCU'; Name = 'OneDrive'; Command = 'C:\OneDrive\OneDrive.exe'; Enabled = $true }
Assert-True (Test-FreshkitStartupMatch $steam 'Steam' '') 'entries match by app name'
Assert-True (Test-FreshkitStartupMatch $helper 'Something' 'Tool Box') 'entries match by install folder name'
Assert-True (-not (Test-FreshkitStartupMatch $helper 'Something' 'C:\Apps\Tool Box')) 'folder rules are names, never paths'
Assert-True (-not (Test-FreshkitStartupMatch $other 'Steam' 'Steam')) 'unrelated entries never match'

$calls = New-Object System.Collections.ArrayList
$setter = { param($s, $n, $e) [void]$calls.Add("$s|$n|$e") }
$copyRules = @([pscustomobject]@{ App = 'Steam'; Folder = 'Steam' }, [pscustomobject]@{ App = 'Tool Box'; Folder = 'Tool Box' })
$done = @(Disable-FreshkitStartupFor -Rules $copyRules -Entries @($steam, $helper, $off, $other) -Setter $setter 6>$null)
Assert-True ($calls.Count -eq 2 -and $calls -contains 'HKCU|Steam|False' -and $calls -contains 'HKLM|Updater|False') "only enabled matching entries are switched off ($($calls -join ', '))"
Assert-True ($done.Count -eq 2 -and $done -contains 'Steam') 'switched-off entries are reported'
$calls.Clear()
$done = @(Disable-FreshkitStartupFor -Rules @() -Entries @($steam) -Setter $setter 6>$null)
Assert-True ($calls.Count -eq 0 -and $done.Count -eq 0) 'no rules change nothing'
Write-Host 'Gaming tweak and startup rule tests passed.'
