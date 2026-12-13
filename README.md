# Vensterbaas

Eigen Windows-tool voor vensters en meerdere schermen. Featureplan en fasering: [docs/PLAN.md](docs/PLAN.md).

## Fase 1 (nu)
- 30 functies: helften, kwarten, derden, centreren, maximaliseren, naar ander scherm, over alle schermen, altijd bovenop, doorzichtig.
- Sneltoetsen per functie (standaard `Ctrl+Alt+…`, aan te passen in `instellingen.json`).
- Window snapping tegen schermranden en buurvensters bij loslaten (Shift ingedrukt = niet snappen).
- Vensterprofielen opslaan en terugzetten.
- Achtergrond per scherm met diashow uit een map.

## Triggers (fase 2)
Lijst `Triggers` in `instellingen.json`. Gebeurtenissen: `VensterGemaakt` (eenmalig per nieuw appvenster), `VensterFocus`, `Ontgrendeld`, `Idle` en `WeerActief` (met `Minuten`), `Gestart`.
Voorwaarden (allemaal optioneel): `Proces`, `Titel`, `Klasse` met `Hoe` = `Bevat` | `IsGelijk` | `Regex` (hoofdletters tellen niet), en `Scherm` (1, 2, ... van links naar rechts). Bij gebeurtenissen zonder eigen venster gelden ze voor het actieve venster.
Acties, in volgorde: `functie` (id uit het traymenu, op het venster) of `programma` (met optioneel `Argumenten`). Nieuwe soorten, zoals straks `script`, haken in via `TriggerActies.Registreer`.
```json
"Triggers": [
  {
    "Naam": "Kladblok rechts",
    "Gebeurtenis": "VensterGemaakt",
    "Proces": { "Tekst": "notepad.exe", "Hoe": "IsGelijk" },
    "Titel": { "Tekst": "Kladblok", "Hoe": "Bevat" },
    "Scherm": 2,
    "Acties": [ { "Soort": "functie", "Functie": "rechts-helft" } ]
  },
  {
    "Naam": "Na pauze mail openen",
    "Gebeurtenis": "WeerActief",
    "Minuten": 15,
    "Acties": [ { "Soort": "programma", "Programma": "%ProgramFiles%\\Mozilla Thunderbird\\thunderbird.exe" } ]
  }
]
```
Na wijzigen: traymenu, *Instellingen herladen*.

## Bureaubladiconen (fase 2)
Traymenu *Bureaubladiconen*: *Indeling opslaan…* legt naam en positie van elk bureaubladicoon vast, plus de schermindeling, in `<gegevensmap>\iconen\<naam>.json`. *Laden: <naam>* zet ze terug: koppelen op naam, nieuwe en verdwenen iconen worden overgeslagen en geteld. Is de schermindeling veranderd, dan gaat elk icoon naar dezelfde relatieve plek op het scherm met hetzelfde volgnummer. Staat *automatisch schikken* of *uitlijnen op raster* aan, dan meldt Vensterbaas dat, want Windows kan de iconen dan verschuiven.
Alleen-lezen controle van het echte bureaublad: `Proefbank.exe --lees-bureaublad`.

## Monitorprofielen (fase 2)
Traymenu, *Monitorprofielen*: huidige schermindeling opslaan (per scherm resolutie, verversing, positie, hoofdscherm, rotatie, aan/uit) als JSON in `<gegevensmap>\monitorprofielen`. Laden koppelt op monitor-id (devicepath), niet op volgorde; een scherm dat niet is aangesloten wordt overgeslagen en gemeld. Windows toetst het profiel eerst (`SDC_VALIDATE`); na toepassen 15 s *Houden* of *Terugzetten* (vanzelf terugzetten). Pas na *Houden* gaat de stand in de Windows-database.

Proef zonder iets te veranderen (alleen uitlezen en `SDC_VALIDATE`), te draaien in een consolesessie (in een RDP-sessie weigert Windows elke meegegeven indeling met 87):
```powershell
tools\Proefbank\bin\Release\net8.0-windows\Proefbank.exe --monitorproef [uitslag.txt]
```

## Alt+Tab-wisselaar (fase 3)
Traymenu *Alt+Tab-wisselaar* (standaard uit). Aan: Alt+Tab en Alt+Shift+Tab openen een eigen wisselaar; Alt loslaten kiest, Esc annuleert. Standen in `instellingen.json` onder `AltTab.Stand`: `DitScherm` (alleen vensters van het huidige scherm), `AlleVensters`, `AlleSchermenEigen` (op elk scherm een wisselaar met de eigen vensters), `AlleSchermenAlles`. `AltTab.SchermVan`: `ActiefVenster` of `Muis`.
De toetsenbordhook slikt alleen Tab en Esc, nooit Alt; faalt de hook, dan werkt Windows' eigen Alt+Tab. Proefroute zonder toetsen: bericht `Vensterbaas.AltTab.Proef` (wParam 0 open, 1 volgende, 2 vorige, 3 kies, 4 annuleer) aan het venster "Vensterbaas Alt+Tab ontvanger".

## Taakbalk per scherm (fase 3)
Traymenu *Taakbalk per scherm*, of `Taakbalk` in `instellingen.json` (standaard uit):
`Schermen` leeg = alle schermen behalve het hoofdscherm, anders de gekozen nummers (1, 2, ... van links naar rechts);
`Positie` `Onder` of `Boven`; `KnopBreedte` in logische pixels (knoppen krimpen bij veel vensters); `ToonKlok`.
Elke balk is een appbar (`SHAppBarMessage`), dus het werkgebied van dat scherm krimpt mee. Klik = activeren of
minimaliseren, middelklik = sluiten, rechtsklik = naar ander scherm / altijd bovenop / sluiten; boven een knop blijven = voorbeeld.

## Schermbeveiliging (fase 3)
Eigen screensaver over meerdere schermen; Windows' eigen screensaverinstelling blijft onaangeroerd. Standaard uit. Traymenu *Schermbeveiliging*: *Nu starten*, aan/uit na N minuten zonder invoer, *Gespreid over alle schermen* (één bron over de omhullende van alle schermen) of *Per scherm een eigen bron*. Bronnen: `zwart`, `diashow:<map>`, of een Windows-screensaver (`Mystify.scr`, kale naam = System32), die in preview-modus (`/p <hwnd>`) in een randloos topmost venster per scherm draait.
Stopt bij een toets, muisknop of muisbeweging boven `StopDrempel` (fysieke pixels); de .scr-processen worden dan beëindigd (alleen de eigen, ook via een job als Vensterbaas onverwacht stopt). Start niet bij een volledig-scherm-app of presentatiemodus, of als een proces uit `Uitsluiten` draait. Ook als functie `schermbeveiliging-starten` (sneltoets, trigger).
```json
"Schermbeveiliging": { "Aan": true, "Minuten": 10, "Modus": "PerScherm", "Bron": "zwart",
  "Schermen": [ { "Scherm": 1, "Bron": "Mystify.scr" }, { "Scherm": 2, "Bron": "diashow:D:\\Foto's" } ],
  "Uitsluiten": [ "vlc.exe" ], "StopDrempel": 10, "DiashowSeconden": 10 }
```

## Bouwen en testen
```powershell
dotnet build -c Release
dotnet test -c Release
```

Live proef zonder muis of toetsenbord over te nemen: de proefbank draait Vensterbaas en testvensters op een eigen onzichtbaar bureaublad.
```powershell
tools\Proefbank\bin\Release\net8.0-windows\Proefbank.exe src\Vensterbaas.App\bin\Release\net8.0-windows\Vensterbaas.exe
```

Gegevens staan in `%APPDATA%\Vensterbaas` (of de map uit `VENSTERBAAS_MAP`).

## Publiceren en installeren (fase 4)
`powershell -ExecutionPolicy Bypass -File tools\publiceer.ps1` bouwt, test en zet een self-contained `Vensterbaas.exe` (win-x64, één bestand) in `artifacts\publish\`. Is Inno Setup 6 aanwezig, dan komt de installer in `artifacts\installer\`; anders wordt die stap overgeslagen.
De installer werkt per gebruiker (`%LOCALAPPDATA%\Programs\Vensterbaas`, geen admin). Stil: `/VERYSILENT /SUPPRESSMSGBOXES`, met autostart erbij `/TASKS="autostart"`. Verwijderen haalt de autostart weg en laat `%APPDATA%\Vensterbaas` staan.
`Vensterbaas.exe --versie` en `--zelftest` sluiten direct af.

## Beheerdersbeleid
Kopieer `beleid\Vensterbaas.admx` en de mappen `nl-NL`/`en-US` naar `%SystemRoot%\PolicyDefinitions` (of de centrale opslag). Waarden onder `Software\Policies\Vensterbaas`: DWORD `Uit<Functie>` (Snappen, Muisbeheer, Dimmen, Triggers, Scripts, Taakbalk, AltTab, Schermbeveiliging, Tweaks), `ScriptsVerbieden`, `InstellingenVergrendelen`, en tekst `WallpaperMap`. HKLM wint van HKCU wint van `instellingen.json`. Vastgelegde menu-items zijn grijs; een gewijzigd beleid gaat in na *Instellingen herladen*.
