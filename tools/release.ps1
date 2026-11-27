# Freshkit release: checks, tests, builds and (with -Publish) tags and publishes a GitHub release.
# Without -Publish it changes nothing outside obj\ and only prints what would be released.
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.1.0            # dry run
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.1.0 -Publish   # tag, push tag, release
# Release notes: docs\releases\v<version>.md (required to publish).
param([Parameter(Mandatory=$true)][string]$Version,[switch]$Publish,[switch]$SkipTests,[string]$Exe='',[switch]$Ci)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Set-Location $root
function Fail([string]$Message){Write-Host ('ERROR: '+$Message);exit 1}
if($Version -notmatch '\A\d+\.\d+\.\d+\z'){Fail 'Use a version like 1.2.3.'}
$tag='v'+$Version
$program=[IO.File]::ReadAllText((Join-Path $root 'src\app\Program.cs'))
if($program -notmatch ('AssemblyVersion\("'+[regex]::Escape($Version)+'\.0"\)')){Fail ('src\app\Program.cs AssemblyVersion is not '+$Version+'.0. Update it (and AssemblyFileVersion) first.')}
if($Ci -and $Publish){
    # A release published from a PC also pushes the tag; the workflow then has nothing to do.
    & gh release view $tag *> $null
    if($LASTEXITCODE -eq 0){Write-Host ('Release '+$tag+' already exists; nothing to do.');exit 0}
}
$notes=Join-Path $root ('docs\releases\'+$tag+'.md')
if($Publish -and -not (Test-Path -LiteralPath $notes)){Fail ('Write the release notes in docs\releases\'+$tag+'.md first.')}
if(-not $Ci){
    if(@(git status --porcelain).Count){Fail 'Commit or set aside local changes first.'}
    if((git rev-parse --abbrev-ref HEAD) -ne 'main'){Fail 'Release from main.'}
    git fetch --quiet origin
    if((git rev-parse HEAD) -ne (git rev-parse origin/main)){Fail 'main is not the same as origin/main. Push or pull first.'}
}
if(-not $SkipTests){
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tests\run-all.ps1')
    if($LASTEXITCODE){Fail 'Tests failed.'}
}
if(-not $Exe){
    # A separate output folder, so a running copy of dist\Freshkit.exe can't block the release build.
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1') -OutDir (Join-Path $root 'obj\release')
    if($LASTEXITCODE){Fail 'Build failed.'}
    $Exe=Join-Path $root 'obj\release\Freshkit.exe'
}
$file=Get-Item -LiteralPath $Exe
if($file.VersionInfo.FileVersion -ne ($Version+'.0')){Fail ('The EXE reports version '+$file.VersionInfo.FileVersion+'.')}
$hash=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ('Freshkit '+$Version+'  '+[math]::Round($file.Length/1MB,1)+' MB  SHA-256 '+$hash)
if(-not $Publish){Write-Host 'Dry run: nothing was tagged or published. Add -Publish to release.';exit 0}
$body=[IO.File]::ReadAllText($notes)+"`n`nSHA-256: ``"+$hash+"``"
$bodyFile=Join-Path $root 'obj\release-notes.md';[IO.File]::WriteAllText($bodyFile,$body,(New-Object Text.UTF8Encoding($false)))
if(-not $Ci){
    if(@(git tag -l $tag).Count){Fail ('Tag '+$tag+' already exists.')}
    git tag -a $tag -m ('Freshkit '+$Version);if($LASTEXITCODE){Fail 'Tagging failed.'}
    git push origin $tag;if($LASTEXITCODE){Fail 'Pushing the tag failed.'}
}
gh release create $tag ($file.FullName+'#Freshkit.exe') --title ('Freshkit '+$Version) --notes-file $bodyFile --verify-tag
if($LASTEXITCODE){Fail 'Publishing the release failed. The tag exists; fix the problem and run gh release create, or rerun with -Ci.'}
Write-Host ('Published Freshkit '+$Version)
