# Vensterbaas

Eigen Windows-tool voor vensters en meerdere schermen. Featureplan en fasering: [docs/PLAN.md](docs/PLAN.md).

## Fase 1 (nu)
- 30 functies: helften, kwarten, derden, centreren, maximaliseren, naar ander scherm, over alle schermen, altijd bovenop, doorzichtig.
- Sneltoetsen per functie (standaard `Ctrl+Alt+…`, aan te passen in `instellingen.json`).
- Window snapping tegen schermranden en buurvensters bij loslaten (Shift ingedrukt = niet snappen).
- Vensterprofielen opslaan en terugzetten.
- Achtergrond per scherm met diashow uit een map.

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
