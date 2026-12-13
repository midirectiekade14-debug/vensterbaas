# Voorbeeldscripts (Scripted Functions)

Kopieer een `.cs`-bestand naar `<gegevensmap>/scripts` (standaard `%APPDATA%\Vensterbaas\scripts`).
Elk script wordt functie `script:<bestandsnaam zonder .cs>`: in het traymenu onder *Functies → Scripts*,
te koppelen aan een sneltoets en bruikbaar in een trigger:

```json
"Sneltoetsen": [ { "Toetsen": "Ctrl+Alt+C", "Functie": "script:venster-1280x720-centreren" } ],
"Triggers": [ { "Naam": "Kladblok centreren", "Gebeurtenis": "VensterGemaakt",
                "Proces": { "Tekst": "notepad" },
                "Acties": [ { "Soort": "script", "Script": "venster-1280x720-centreren" } ] } ]
```

`Script` in een trigger mag een scriptnaam zijn, een pad naar een `.cs`/`.csx`-bestand of losse C#-code.

## API in een script
| Naam | Betekenis |
|---|---|
| `Venster` | het doelvenster (actief venster of venster van de trigger); kan `null` zijn |
| `Schermen` | alle schermen (`Scherm.Alle()`), van links naar rechts, fysieke pixels |
| `Vensters` | alle zichtbare appvensters, bovenste eerst |
| `Functies.Uitvoeren(id, venster?)` | ingebouwde functie of ander script uitvoeren, bijv. `"centreren"` |
| `Log(tekst)` | regel in het logboek |
| `Stop` | `CancellationToken` die afgaat als de tijdslimiet (10 s) om is |

Standaard-imports: `System`, `System.Linq`, `Vensterbaas.Kern`. Een script wordt één keer gecompileerd en
opnieuw zodra het bestand wijzigt. Fouten komen met regelnummer in het logboek en als ballon in de tray.
Lussen worden na de tijdslimiet afgebroken; een script dat blijft hangen in iets niet-afbreekbaars
(zoals `Thread.Sleep`) wordt losgelaten en houdt de app niet op.
