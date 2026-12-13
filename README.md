# Vensterbaas

Eigen Windows-tool voor vensters en meerdere schermen. Featureplan en fasering: [docs/PLAN.md](docs/PLAN.md).

## Fase 1 (nu)
- 30 functies: helften, kwarten, derden, centreren, maximaliseren, naar ander scherm, over alle schermen, altijd bovenop, doorzichtig.
- Sneltoetsen per functie (standaard `Ctrl+Alt+…`, aan te passen in `instellingen.json`).
- Window snapping tegen schermranden en buurvensters bij loslaten (Shift ingedrukt = niet snappen).
- Vensterprofielen opslaan en terugzetten.
- Achtergrond per scherm met diashow uit een map.

## Online achtergrondbronnen (fase 4)
Traymenu *Achtergrond*, *Online bron voor scherm N…*, of als `Bron` in `instellingen.json`: `bing` (beeld van de dag), `wikimedia` (Picture of the Day, alleen afbeeldingen), `unsplash:<zoekterm>` of `pexels:<zoekterm>`.
Unsplash en Pexels vragen een API-sleutel uit `VENSTERBAAS_UNSPLASH_KEY` / `VENSTERBAAS_PEXELS_KEY`, of uit `sleutels.json` in de gegevensmap (`{ "unsplash": "…", "pexels": "…" }`). Zonder sleutel wordt de bron overgeslagen, met een melding in log en tray.
Bestanden komen in `<gegevensmap>\online\<bron>\` met een `.json` met bronvermelding ernaast; traymenu *Over deze achtergrond* toont die per scherm. `Wallpaper.OnlineMaximum` (standaard 30) per bron, de oudste gaan eruit; hoogstens één ophaalpoging per `Wallpaper.OnlineVerversMinuten` (standaard 180). Zonder netwerk blijft de cache in gebruik.
Proef zonder iets als achtergrond te zetten: `Proefbank.exe --online-wallpaper [uitslag.txt]`.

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

## Scherm splitsen (fase 3)
Traymenu *Scherm splitsen*: Uit, 2 kolommen, 3 kolommen of 2x2 voor het scherm onder de muis, plus vinkjes *Maximaliseren binnen deel* en *Scheidingslijnen tonen*. Alleen-lezen controle van de monitor-ids: `Proefbank.exe --lees-splitsids`. Elk deel telt dan als apart scherm: helften, kwarten, centreren, volgend/vorig scherm, naar-scherm-N, alles-naar-dit-scherm en snappen werken per deel; nummers lopen door (schermen links→rechts, binnen een scherm de delen in leesvolgorde). Functie `maximaal-in-deel` vult precies het deel.
`instellingen.json` → `Splitsen`: `Schermen` (stabiele monitor-id uit DisplayConfigGetDeviceInfo, of de apparaatnaam zoals `\\.\DISPLAY1` als de id niet te lezen is; oude sleutels met een apparaatnaam worden bij het laden stil omgezet → lijst delen als fracties `Links/Boven/Breedte/Hoogte` van het werkgebied, eigen percentages mogelijk), `MaximaliserenInDeel` (echt maximaliseren onderscheppen, standaard uit; nogmaals maximaliseren zet het venster terug), `Scheidingslijnen` (klik-door lijn tussen de delen, standaard uit), `LijnDikte`, `LijnKleur`.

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

## Vergrendelscherm en Windows-tweaks (fase 3)
Traymenu *Vergrendelscherm*: afbeelding of map kiezen (bij een map wisselend: niet, elk kwartier, elk uur, elke dag; willekeurig of op volgorde), kleur *Geen*/*Grijswaarden*/*Sepia*, positie *Vullen* (bijsnijden) of *Passen* (zwarte rand). Vensterbaas bewerkt de afbeelding vooraf naar de fysieke resolutie van het hoofdscherm in `<gegevensmap>\vergrendelscherm` en zet hem via WinRT `LockScreen.SetImageFileAsync`. Instellingen in `vergrendelscherm.json`. Het App-project bouwt daarvoor op `net8.0-windows10.0.19041.0`; de uitvoer blijft in `bin\Release\net8.0-windows`.

Traymenu *Windows-tweaks*, elk los aan/uit:
- *Klassiek contextmenu in Verkenner*: `HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32` (standaardwaarde leeg). Werkt na *Verkenner herstarten…* (met waarschuwing, alleen op verzoek) of opnieuw aanmelden.
- *Vergrendelscherm overslaan*: `HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization\NoLockScreen` = 1. Vraagt beheerdersrechten: na uitleg start Vensterbaas een apart hulpproces (`Vensterbaas.exe --verhoogd-tweak …`) dat je zelf in UAC bevestigt.
- *Win+X-menu op muispositie*: eigen sneltoets (standaard `Ctrl+Alt+X`, in `tweaks.json`) opent een snelmenu met dezelfde soort snelkoppelingen waar de muis staat. Geen register.

Vóór elke wijziging gaat de oude waarde naar `<gegevensmap>\tweaks-terugzet.json`; *Alles terugzetten…* zet die terug (HKLM via het hulpproces). *Welke registerwaarden?* toont precies wat elke tweak raakt.
Alleen-lezen controle op deze pc: `Proefbank.exe --lees-tweaks [uitslag.txt]` (register achter een alleen-lezen laag) en `Vensterbaas.exe --lees-vergrendelscherm <uitslag.txt>`.

## Bediening op afstand (fase 4)
Traymenu *Bediening op afstand* (standaard uit): *Aan*, *Bereikbaar via het netwerk (LAN)…*, *Koppel-QR tonen…*, *Token vernieuwen*.
Een kleine eigen HTTP-server (TcpListener, geen beheerdersrechten of URL-ACL) luistert standaard alleen op `127.0.0.1`; pas met `Remote.LanToestaan` op alle adressen. Poort in `Remote.Poort` (1025-65535, standaard 47800). Vensterbaas wijzigt geen firewallregels; Windows Firewall kan bij LAN om toestemming vragen.
Beveiliging: token van 32 willekeurige bytes (base64url) in `<gegevensmap>\opafstand-token.txt`, verplicht op elke aanvraag als header `X-Vensterbaas-Token` (of `Authorization: Bearer`) of als cookie. De koppel-QR bevat een eenmalige code (10 minuten geldig) die de cookie zet. Constant-time vergelijken; na 10 mislukte pogingen per minuut 5 minuten blokkade (429). POST met alleen een cookie vraagt ook header `X-Vensterbaas` (tegen CSRF). Alleen deze acties bestaan:
`GET /api/status`, `GET /api/functies`, `POST /api/functie/{id}` (op het voorgrondvenster, zelfde route als sneltoetsen), `POST /api/profiel/{naam}`, `POST /api/wallpaper/volgende`, `POST /api/monitor/dim[?aan=1|0]` (zonder parameter: wisselen). `GET /` is de telefoonpagina (ingebakken, geen CDN).
De QR-code maakt Vensterbaas zelf (Kern/QrCode.cs, bytemodus, niveau M). Beeldcontrole zonder iets te tonen: `Vensterbaas.exe --koppel-qr-beeld <pad.png>`.

## Talen (fase 4)

De gebruikersinterface is Nederlands (standaard) of Engels. Instelling `Taal` in instellingen.json: `"auto"` (Windows-UI-taal; een andere taal dan nl/en wordt Nederlands), `"nl"` of `"en"`; of kies in het traymenu **Taal / Language**, dat bouwt het menu meteen opnieuw op. Teksten staan per sleutel in `src/Vensterbaas.Kern/Talen/nl.json` en `en.json` (ingebakken in de dll, dus ook in de single-file exe) en worden opgehaald met `Tekst.T("sleutel")`; menu-items krijgen de sleutel als `Name`, zodat het beheerdersbeleid in elke taal hetzelfde grijs maakt. De telefoonpagina van Bediening op afstand volgt `?taal=nl|en`, anders de Accept-Language van de telefoon. Ook Kern-teksten volgen de taal: functienamen (`Functie.Weergave`, ook in /api/functies), het Win+X-menu, scriptmeldingen (`ScriptUitkomst.Weergave`) en meldingen via `MeldingFout`. Logregels en functie-id's blijven Nederlands. Proef: Proefbank-stap `taal:` (`Vensterbaas.exe --taalproef <bestand>` alleen op het onzichtbare bureaublad).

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
