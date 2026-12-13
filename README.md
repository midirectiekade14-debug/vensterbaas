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

## Taakbalk per scherm (fase 3)
Traymenu *Taakbalk per scherm*, of `Taakbalk` in `instellingen.json` (standaard uit):
`Schermen` leeg = alle schermen behalve het hoofdscherm, anders de gekozen nummers (1, 2, ... van links naar rechts);
`Positie` `Onder` of `Boven`; `KnopBreedte` in logische pixels (knoppen krimpen bij veel vensters); `ToonKlok`.
Elke balk is een appbar (`SHAppBarMessage`), dus het werkgebied van dat scherm krimpt mee. Klik = activeren of
minimaliseren, middelklik = sluiten, rechtsklik = naar ander scherm / altijd bovenop / sluiten; boven een knop blijven = voorbeeld.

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
