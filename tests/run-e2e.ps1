# End-to-end UI tests: compiles the app with tests\E2eTests.cs using exactly the sources, references and embedded
# resources of build.ps1 (its response file), then drives the real window off-screen. Nothing is installed or changed:
# processes, pickers, the data folder and the network are all answered inside the test (see E2eTests.cs).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$buildRsp = Join-Path $root 'obj\Freshkit.rsp'
if (-not (Test-Path $buildRsp)) { & (Join-Path $root 'build.ps1') | Out-Null }
$out = Join-Path $root 'obj\E2eTests.exe'
$lines = foreach ($line in [IO.File]::ReadAllLines($buildRsp)) {
    switch -Regex ($line) {
        '^"/target:' { '"/target:exe"'; continue }
        '^"/out:' { '"/out:' + $out + '"'; continue }
        '^"/win32(manifest|icon):' { $line; continue }
        default { $line }
    }
}
$lines += '"/main:Freshkit.E2eTests"'
$lines += '"' + (Join-Path $PSScriptRoot 'E2eTests.cs') + '"'
$rsp = Join-Path $root 'obj\E2eTests.rsp'
[IO.File]::WriteAllLines($rsp, [string[]]$lines)
& "$fw\csc.exe" "@$rsp"
if ($LASTEXITCODE) { throw 'End-to-end test compilation failed' }
& $out
if ($LASTEXITCODE) { throw 'End-to-end tests failed' }
