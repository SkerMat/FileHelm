param([string]$OutputName = 'FileHelm.exe')

$ErrorActionPreference = 'Stop'

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}

$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Na zostavenie je potrebný .NET Framework 4.8.'
}

$references = @(
    'WPF\PresentationFramework.dll'
    'WPF\PresentationCore.dll'
    'WPF\WindowsBase.dll'
    'System.Xaml.dll'
    'System.IO.Compression.dll'
    'System.IO.Compression.FileSystem.dll'
    'System.Runtime.dll'
    'System.Threading.Tasks.dll'
    'System.IO.dll'
    'System.Windows.Forms.dll'
    'System.Web.Extensions.dll'
    'System.Runtime.WindowsRuntime.dll'
    'System.Runtime.InteropServices.WindowsRuntime.dll'
)
$arguments = @('/nologo', '/codepage:65001', '/target:winexe', '/platform:anycpu', '/optimize+', '/unsafe', '/win32manifest:FileHelm.manifest', '/win32icon:FileHelm.ico',
    "/out:$OutputName", '/resource:MainWindow.xaml,FileHelm.MainWindow.xaml', '/resource:Languages.tsv,FileHelm.Languages.tsv')
$arguments += @('I18n.cs', 'Preferences.cs', 'FolderHandler.cs', 'TransferClipboard.cs')
$arguments += @('Search.cs','Tools.cs','Views.cs','Layout.cs','Analysis.cs','Journal.cs')
$arguments += @('Workspace.cs','Transfers.cs','BatchRename.cs','Preview.cs','ArchiveView.cs','Updates.cs')
$metadata = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\UnionMetadata\*\Windows.winmd" |
    Where-Object { $_.Directory.Name -match '^10\.' } | Sort-Object FullName -Descending | Select-Object -First 1
if (!$metadata) { throw 'Pre náhľad PDF je na zostavenie potrebný Windows 10 alebo 11 SDK.' }
$arguments += "/reference:$($metadata.FullName)"
$arguments += $references | ForEach-Object { "/reference:$(Join-Path $framework $_)" }
$libraries = @('SharpCompress', 'Microsoft.Bcl.AsyncInterfaces', 'System.Threading.Tasks.Extensions',
    'System.Text.Encoding.CodePages', 'System.Memory', 'System.Buffers', 'System.Numerics.Vectors',
    'System.Runtime.CompilerServices.Unsafe')
$arguments += $libraries | ForEach-Object { "/resource:lib\$_.dll,Libraries.$_.dll" }
$arguments += '/resource:lib\ThirdPartyNotices.txt,FileHelm.ThirdPartyNotices.txt'
$arguments += @('/reference:lib\SharpCompress.dll', '/reference:lib\Microsoft.Bcl.AsyncInterfaces.dll',
    '/reference:lib\System.Threading.Tasks.Extensions.dll')
$arguments += @('FileOperations.cs', 'ArchiveReader.cs', 'FileIcon.cs', 'FolderSizes.cs', 'FolderSizeCache.cs', 'SizeStore.cs', 'SpaceAnalysis.cs', 'SpaceMap.cs', 'SessionSettings.cs', 'OpenWith.cs', 'GlassBackdrop.cs', 'FileHelmLogo.cs', 'MainWindow.cs')

Push-Location -LiteralPath $PSScriptRoot
try {
    & $compiler @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Zostavenie aplikácie zlyhalo.' }
    Write-Output (Join-Path $PSScriptRoot $OutputName)
}
finally {
    Pop-Location
}
