# FileHelm

Správca súborov pre Windows 10 a 11. [Stiahnite si FileHelm pre Windows](https://github.com/SkerMat/FileHelm/releases/latest/download/FileHelm-Windows.zip), rozbaľte ZIP a spustite `FileHelm.exe`. Aplikácia používa .NET Framework 4.8 a nepotrebuje inštaláciu.

Pri prvom spustení FileHelm prevezme poslednú reláciu aplikácie Priečinok, ak je dostupná. Nové nastavenia ukladá pri zatvorení do `%LOCALAPPDATA%\FileHelm\session.xml`. Pôvodný súbor ponechá bez zmeny.

## Nastavenia

- Predvoleným jazykom je angličtina. Vpravo hore otvorte **⚙ Settings → Language** a vyberte **Slovenčina**. V ponuke sú aj angličtina, nemčina, francúzština, španielčina, ukrajinčina a ruština. Okno sa znova otvorí v zvolenom jazyku s uloženými panelmi a nastaveniami.
- Ak chcete bežné priečinky vrátane priečinkov na ploche otvárať vo FileHelme, v **Nastaveniach → Otváranie priečinkov** kliknite na **Nastaviť FileHelm ako predvolený** a potvrďte. Voľba je dobrovoľná a platí pre aktuálny účet. Každý takto otvorený priečinok sa zobrazí v ľavom paneli nového okna. Systémové miesta ako Kôš, skratka Win+E a programy, ktoré spúšťajú priamo Prieskumníka, sa tým nemenia.
- Pred presunutím alebo odstránením programu použite **Obnoviť pôvodné nastavenie**. FileHelm vráti predošlú hodnotu predvoleného príkazu pre priečinky v `HKCU\Software\Classes\Directory\shell`. Ak ste program už presunuli, najprv ho vráťte na pôvodné miesto.

## Používanie

- **Karty** má každý panel samostatné. Kliknutím na **+** otvoríte aktuálny priečinok na novej karte. Ďalší priečinok môžete otvoriť na novej karte aj cez pravé tlačidlo. Rad kariet sa posúva kolieskom myši. Pri ďalšom spustení sa karty obnovia.
- **Zobrazenie → Jeden panel** skryje druhý panel a zachová jeho karty. Oba panely opäť zobrazíte klávesom `F11`.
- **Potiahnutím myšou** prenesiete súbory medzi panelmi, do priečinka alebo medzi FileHelmom a plochou Windowsu. Pri pustení vo FileHelme sa v rámci disku položky presúvajú a medzi diskami kopírujú. Klávesom `Ctrl` vynútite kopírovanie a klávesom `Shift` presun.
- **Priebeh prenosu** sa zobrazuje v spodnej lište. Pri kopírovaní uvidíte aj rýchlosť a odhad zostávajúceho času. Prenos možno pozastaviť, obnoviť alebo zrušiť. Zrušenie ponechá už dokončené súbory na mieste. Presun na rovnakom disku môže prebehnúť okamžite.
- **Medzerník** otvorí náhľad obrázka, textu, PDF, hudby alebo videa. Podpora médií závisí od kodekov Windowsu. Pri texte sa zobrazí najviac 131 072 znakov.
- **Hromadné premenovanie** otvoríte klávesom `F2` pri výbere viacerých položiek. Vzor `Výlet-{date}-{n}-{name}` použije dátum zmeny, poradové číslo a pôvodný názov bez prípony. Prípona sa doplní automaticky. Pred potvrdením skontrolujte náhľad.
- **Dvojklikom na archív ZIP, RAR alebo 7z** otvoríte jeho obsah v samostatnom okne. Klávesom Enter otvoríte priečinok, Backspace vás vráti vyššie. Medzerník vytvorí dočasnú kópiu na náhľad súboru do 128 MiB. Tlačidlom **Rozbaliť** rozbalíte iba vybrané položky do nového priečinka so zachovaním ciest. Pri solid archívoch môže byť potrebné prečítať aj predchádzajúce položky.
- **Nastavenia → Skontrolovať aktualizácie** overia najnovšie stabilné vydanie na GitHube. Automatickú kontrolu pri spustení môžete vypnúť. Až po potvrdení FileHelm stiahne ZIP, overí SHA-256 podľa údajov GitHubu, vymení súbor EXE a reštartuje sa. Vyžaduje to právo zápisu do priečinka aplikácie. Pôvodný program zostane vedľa nového ako súbor `.bak`.
- Kliknutím na ikonku disku nad adresným riadkom otvoríte koreň disku v danom paneli. Každý panel zvýrazňuje svoj aktuálny disk. Do predchádzajúceho priečinka sa vrátite skratkou `Alt+←`.
- Pravým kliknutím na súbor alebo priečinok vyberte **Pridať medzi obľúbené**. Funguje aj výber viacerých položiek. Kliknutím na obľúbenú položku vľavo ju otvoríte. Krížik odstráni len odkaz. Po premenovaní alebo presunutí vo FileHelme sa odkaz aktualizuje.
- Šírku stĺpca nastavíte ťahaním za jeho pravý okraj v hlavičke. Dvojklik na predel obnoví automatickú šírku daného stĺpca. Každý panel má vlastné nastavenie.
- Strom priečinkov a rýchle odkazy vľavo otvárajú priečinky v aktívnom paneli. Panel aktivujete kliknutím alebo klávesmi `Ctrl+Tab`.
- Vetvy stromu rozbalíte šípkami pri priečinkoch. Ťahaním predelu medzi stromom a ľavým panelom zmeníte šírku stromu.
- Po spustení sa obnovia priečinky v oboch paneloch, rozbalené vetvy, aktívny panel, filtre a zoradenie.
- Panely majú samostatnú históriu, adresný riadok a zoradenie. Tlačidlom pri vyhľadávacom poli môžete vyhľadávanie rozšíriť aj na podpriečinky.
- Kliknutím na názov priečinka v adresnom riadku doň prejdete. Skryté časti dlhej cesty nájdete pod **…**. Kliknutím na voľné miesto vpravo alebo skratkou `Ctrl+L` označíte celú cestu. Novú cestu otvoríte šípkou vpravo alebo Enterom. Klávesom `Esc` úpravu zrušíte.
- Šípka za názvom priečinka rozbalí jeho podpriečinky. Vybraný podpriečinok sa otvorí v tom istom paneli.
- Kliknutím na hlavičku **Typ** zoradíte položky podľa prípony. Tlačidlo s lievikom pri vyhľadávaní zobrazí iba zvolený typ.
- V ponuke **Zobrazenie** si pre oba panely vyberte **Kompaktné**, **Pôvodné** alebo **Veľké** zobrazenie. Posuvníkmi môžete samostatne meniť veľkosť ikon, písmo názvov, písmo údajov o veľkosti, dátume a type aj rozostup riadkov. Výška riadka sa prispôsobí najväčšiemu prvku. Zmeny vidíte hneď a FileHelm ich pri zatvorení uloží.
- Stĺpec **Veľkosť** priebežne zobrazuje súčet veľkostí súborov vrátane skrytých súborov a podpriečinkov. Výpočet vynechá odkazy na priečinky a body pripojenia. Znak **…** znamená prebiehajúci výpočet a **≥** označuje čiastočný súčet pri nedostupnom obsahu.
- Spodná lišta každého panela ukazuje veľkosť celého otvoreného priečinka aj pri filtrovaní. V koreni disku zobrazuje obsadené miesto a celkovú kapacitu. Po prejdení myšou nad údaj sa zobrazí aj voľné miesto.
- Oba panely zdieľajú vypočítané veľkosti počas behu aplikácie. Po prepnutí na iný disk sa rozbehnutý výpočet dokončí na pozadí. V pamäti majú prednosť výsledky zobrazených priečinkov.
- Po zmene súboru sa pri ďalšom načítaní prepočíta dotknutá vetva. Ak disk nepodporuje sledovanie zmien, výsledky sa používajú najviac minútu. Skratka `Ctrl+R` vynúti nový výpočet.
- Vpravo hore kliknite na **Téma** a vyberte **Tmavá**, **Svetlá** alebo **Sklenená**. Zmeny vidíte hneď a pri zatvorení si ich FileHelm zapamätá.
- V ponuke **Téma → Farba akcentu** si nezávisle od témy vyberte tyrkysovú (predvolená), modrú, zelenú, červenú, fialovú alebo oranžovú. Výber ihneď zmení logo v záhlaví, ovládacie ikony a zvýraznenia. Ikona súboru `FileHelm.exe` zostáva tyrkysová.
- V **Téma → Sklenená** nastavte **Odtieň skla** na **Svetlý** alebo **Tmavý**. Pri znižovaní priehľadnosti sa pozadie približuje zvolenému odtieňu. Farba textu, ikon a ponúk sa prispôsobí.
  - **Priehľadnosť** určuje, koľko pozadia uvidíte. Pri 0 % je okno nepriehľadné. **Rozmazanie pozadia** vyberáte samostatne z možností **Žiadne**, **Jemné** a **Mliečne**. Vzhľad efektov závisí aj od verzie Windowsu.
  - **Tónovanie akcentom** pridáva sklu vybranú farbu. **Krytie panelov** zosilní pozadie zoznamov a líšt, ak sa vám pri vysokej priehľadnosti ťažko číta text.
  - Pre takmer číre sklo nastavte priehľadnosť na 100 %, rozmazanie na **Žiadne** a tónovanie aj krytie panelov na 0 %.
  - **Obnoviť sklo** vráti tmavý odtieň, priehľadnosť 65 %, mliečne rozmazanie a oba doplnkové posuvníky na 0 %. Farba akcentu zostane zachovaná.
- Ak sa sklo nezobrazuje, skontrolujte **Nastavenia → Prispôsobenie → Farby → Efekty priehľadnosti** vo Windowse. Pri nedostupnom efekte alebo zapnutom vysokom kontraste ostane pozadie nepriehľadné.
- **Otvoriť v programe…** po pravom kliknutí na súbor ponúkne nainštalované aplikácie a výber vlastného programu. **Len raz** zachová predchádzajúcu voľbu. **Vždy vo FileHelm** uloží aplikáciu pre danú príponu v oboch paneloch aj po reštarte. **Zrušiť** alebo `Esc` zavrie okno bez otvorenia súboru.
- Ak sa chcete vrátiť k predvolenej aplikácii Windowsu, vyberte prvý riadok **Podľa nastavení Windowsu** a potvrďte **Vždy vo FileHelm**. Ak chcete zmeniť nastavenie pre celý systém, kliknite na **Predvolené aplikácie Windowsu** a vyhľadajte príponu, napríklad `.wav`.
- **Vlastnosti** v ponuke po pravom kliknutí zobrazia cestu, typ, veľkosť a dátumy položky. Tlačidlo **Kopírovať cestu** vloží celú cestu do schránky. Dialóg otvoríte aj skratkou `Alt+Enter`.
- Kopírovanie a presun smerujú do priečinka otvoreného v druhom paneli. Na prácu so schránkou použite `Ctrl+C`, `Ctrl+X` a `Ctrl+V`.
- Ak je názov v cieli obsadený, FileHelm zobrazí zdroj a cieľ. Pri práci s viacerými položkami môžete zaškrtnúť **Použiť pre všetky**. Zvolená akcia sa použije na zostávajúce konflikty v tomto presune alebo kopírovaní. Položky s voľným názvom sa prenesú ako zvyčajne.
  - **Prepísať** nahradí cieľový súbor. Pri priečinkoch zlúči obsah a nahradí súbory na zhodných cestách. Ostatné súbory v cieli zachová.
  - **Preskočiť** ponechá obe položky na mieste a pokračuje ďalšou. Rovnako funguje `Esc` alebo zatvorenie dialógu.
  - **Premenovať** umožní zadať nový názov presúvanej alebo kopírovanej položky. Prípona súboru zostane mimo výberu. Pri voľbe **Použiť pre všetky** dostanú ďalšie konfliktné položky zadaný názov s číslom a zachovajú si vlastnú príponu, napríklad `Výlet.jpg`, `Výlet (2).png`. Obsadené čísla sa preskočia.
  - **Uložiť kópiu** zachová obe verzie v cieli. V slovenčine vznikne napríklad `plán-kópia.pdf`, potom `plán-kópia (2).pdf`. Označenie kópie sa riadi jazykom aplikácie. Pri presune sa položka zo zdrojového priečinka presunie pod novým názvom.
- Pri vložení vystrihnutých súborov do ich pôvodného priečinka zostanú na mieste. Po čiastočnom presune ostanú v schránke na ďalší pokus iba nepresunuté položky, pokiaľ ste medzičasom do schránky nedali niečo iné.
- **Do Koša** a **Trvalo vymazať** sú samostatné príkazy. Trvalé vymazanie po potvrdení odstráni aj obsah vybraných priečinkov. Túto operáciu nemožno vrátiť späť.
- Tlačidlo **Komprimovať** vytvorí ZIP z vybraných položiek. Tlačidlo **Rozbaliť** aj ponuka po pravom kliknutí podporujú **ZIP, RAR a 7z**. Môžete vybrať aj viac rôznych archívov naraz. Každý sa rozbalí do vlastného priečinka vo zvolenom cieli.
- Pri rozbaľovaní sa kontroluje veľkosť a integrita súborov. Ak kontrola zlyhá, program zobrazí chybu a neuloží neúplný výsledný priečinok. Používajte jednodielne archívy bez hesla.
- Komprimovanie neprepíše existujúci súbor. Pri rozbaľovaní sa v prípade zhodného názvu vytvorí očíslovaný priečinok.
- Tlačidlo **Skryté** prepína zobrazenie skrytých a systémových položiek.

| Skratka | Akcia |
| --- | --- |
| `F2` | Premenovať |
| `Ctrl+T` / `Ctrl+W` | Nová karta / zavrieť kartu |
| `Ctrl+Page Up` / `Ctrl+Page Down` | Predchádzajúca / ďalšia karta |
| `F11` | Prepnúť jeden alebo dva panely |
| Medzerník | Otvoriť alebo zavrieť náhľad |
| `F5` | Kopírovať do druhého panela |
| `F6` | Presunúť do druhého panela |
| `F7` | Vytvoriť priečinok |
| `Del` | Presunúť do Koša |
| `Shift+Del` | Po potvrdení trvalo vymazať bez použitia Koša |
| `Ctrl+L` | Zadať cestu k priečinku |
| `Ctrl+F` | Filtrovať podľa názvu v otvorenom priečinku |
| `Ctrl+Shift+F` | Hľadať podľa názvu aj v podpriečinkoch |
| `Ctrl+R` | Obnoviť oba panely a prepočítať veľkosti |
| `Alt+←` / `Alt+→` | Späť / dopredu |
| `Alt+↑` | Nadradený priečinok |

## Zostavenie zo zdrojového kódu

Na zostavenie je potrebný .NET Framework 4.8 a Windows 10 alebo 11 SDK pre rozhranie PDF. V priečinku projektu spustite v PowerShelli nasledujúci príkaz.

```powershell
.\Zostav.ps1
```

Skript používa kompilátor z .NET Frameworku a vytvorí `FileHelm.exe` vedľa zdrojových súborov.

Preklady z `Languages.tsv` sú zabalené v aplikácii. Prvý stĺpec tvorí slovenský zdrojový text. Zachovajte tabulátory a medzery na okrajoch textov.

Základné testy spustíte príkazom `.\tests\RunFeatures.ps1`. Parameter `-InterfaceTest` otvorí skúšobné okná nad dočasnými údajmi. Parameter `-RegistryTest` preverí registráciu a obnovu v samostatnom dočasnom kľúči bez zmeny priradenia priečinkov. Testy schránky používajú samostatný objekt OLE.

Knižnica SharpCompress a jej závislosti z priečinka `lib` sa zabalia priamo do EXE. Na rozbaľovanie netreba inštalovať WinRAR ani 7-Zip. Verzie a licencie sú v [ThirdPartyNotices.txt](lib/ThirdPartyNotices.txt).

## Overenie archívov

Po zostavení spustite `python tests/ZipTests.py` s Pythonom 3.10 alebo novším. Testy volajú funkcie v `FileHelm.exe` a porovnávajú výsledky s knižnicou `zipfile`. Testovacie súbory vznikajú v dočasnom priečinku a po skončení sa odstránia.

Príkaz `python tests/ArchiveTests.py` otestuje aj RAR a 7z. Na vytvorenie skúšobných archívov používa `Rar.exe`, `7z.exe` a systémový `tar.exe` s podporou 7z. Cesty k prvým dvom nástrojom možno zadať parametrami `--rar` a `--sevenzip`.
