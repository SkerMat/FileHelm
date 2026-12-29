$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $app = Get-Item -LiteralPath 'FileHelm.exe'
    $dist = New-Item -ItemType Directory -Force -Path 'dist'
    $zip = Join-Path $dist.FullName 'FileHelm-Windows.zip'
    $readme = Join-Path $dist.FullName 'README.txt'
    @"
FileHelm $($app.VersionInfo.ProductVersion) | Windows 10 / 11 | .NET Framework 4.8

Extract all files, then open FileHelm.exe. No installation is needed.
Choose Settings > Language to switch languages.
Choose View > Layout > Minimal for a cleaner workspace.
Ctrl+F opens search and Ctrl+L opens the address bar even when hidden.
Alt+P toggles preview. Ctrl+mouse wheel changes the folder layout.
Ctrl+Z undoes supported operations. Ctrl+Y redoes them.
Folder totals are saved on exit. ≈ marks an estimate being verified.
Ctrl+R refreshes both panes and recalculates folder sizes.
F5 copies to the opposite pane. F6 moves to the opposite pane.
If you set FileHelm as the default folder handler, restore the previous
handler in Settings before moving or deleting FileHelm.exe.

Rozbaľte všetky súbory a spustite FileHelm.exe. Inštalácia nie je potrebná.
Slovenčinu vyberiete cez Settings > Language > Slovenčina.
V ponuke Zobrazenie > Rozloženie > Minimálne skryjete pomocné lišty.
Ctrl+F otvorí hľadanie a Ctrl+L adresný riadok aj po skrytí.
Alt+P prepne náhľad. Ctrl+koliesko zmení zobrazenie priečinka.
Ctrl+Z vráti podporované operácie. Ctrl+Y ich zopakuje.
Veľkosti priečinkov sa pri zatvorení uložia. ≈ označuje overovaný odhad.
Ctrl+R obnoví oba panely a prepočíta veľkosti priečinkov.
F5 kopíruje do druhého panela. F6 presúva do druhého panela.
Ak ste nastavili FileHelm ako predvolený správca priečinkov, pred presunom
alebo odstránením FileHelm.exe obnovte v nastaveniach pôvodné priradenie.

https://github.com/SkerMat/FileHelm
https://github.com/SkerMat/FileHelm/blob/main/README.sk.md

License: MIT (LICENSE). See ThirdPartyNotices.txt for bundled libraries.
"@ | Set-Content -LiteralPath $readme -Encoding UTF8
    $files = @($app.FullName, $readme, 'LICENSE', 'lib\ThirdPartyNotices.txt')
    Compress-Archive -LiteralPath $files -DestinationPath $zip -Force
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  FileHelm-Windows.zip" | Set-Content -LiteralPath "$zip.sha256" -Encoding ASCII
    Get-Item -LiteralPath $zip, "$zip.sha256"
}
finally {
    Pop-Location
}
