param(
    [string]$App = 'FileHelm.exe',
    [switch]$RegistryTest,
    [switch]$InterfaceTest
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
$driver = Join-Path (Get-Location) ("FeatureDriver-" + [guid]::NewGuid().ToString('N') + '.exe')
try {
    $target = (Resolve-Path -LiteralPath $App).Path
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    if (-not (Test-Path -LiteralPath $fx)) { $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
    $refs = @('WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll','System.Xaml.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll') |
        ForEach-Object { '/r:' + (Join-Path $fx $_) }
    $tests = @('FeatureTests','Version12Tests','Version13Tests','SpaceTests','SavedSizeTests')
    if ($InterfaceTest) { $tests += 'InterfaceTests' }
    foreach ($test in $tests) {
        & (Join-Path $fx 'csc.exe') /nologo /codepage:65001 /target:exe /win32manifest:FileHelm.manifest "/out:$driver" @refs "tests\$test.cs"
        if ($LASTEXITCODE) { throw "Compilation failed: $test" }
        & $driver $target
        if ($LASTEXITCODE) { throw "Failed: $test" }
        if ($RegistryTest -and $test -eq 'FeatureTests') {
            & $driver $target registry
            if ($LASTEXITCODE) { throw "Failed: folder handler" }
        }
    }
} finally {
    if (Test-Path -LiteralPath $driver) { Remove-Item -LiteralPath $driver }
    Pop-Location
}
