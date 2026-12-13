# Vensterbaas — featureplan

Eigen Windows-tool met de functies van DisplayFusion, zelf gebouwd op openbare Windows-API's.
Er wordt niets uit DisplayFusion overgenomen of ontleed: de lijst hieronder komt van de openbare
featurepagina (displayfusion.com/Features, opgehaald 13-12-2026); de techniek per feature is eigen werk.

Stack: C# / .NET 8, WinForms (tray, overlays, appbars), P/Invoke naar user32/shell32/dwmapi.
Instellingen: JSON in `%APPDATA%\Vensterbaas\instellingen.json`.

## Projectindeling
- `src/Vensterbaas.Kern` — interop, monitoren, vensters, geometrie (puur en testbaar), functies, instellingen.
- `src/Vensterbaas.App` — tray-app, modules die hooks en vensters beheren.
- `tests/Vensterbaas.Tests` — xUnit op de pure logica (geometrie, snappen, profielen, sneltoetsen).

## Features en route

| # | Feature (DisplayFusion-naam) | Route in Windows | Fase |
|---|---|---|---|
| 1 | Powerful Functions | Functiebibliotheek: halve/kwart/derde schermen, centreren, naar volgend scherm, over alle schermen maximaliseren, altijd-bovenop, transparantie | 1 |
| 2 | Key Combinations | `RegisterHotKey`, configureerbaar per functie | 1 |
| 3 | Window Snapping | WinEvent `MOVESIZEEND`, venster naar schermrand of buurvenster binnen drempel | 1 |
| 4 | Window Management | zelfde functiebibliotheek, ook vanuit tray-menu | 1 |
| 5 | Window Position Profiles | alle topvensters opslaan (proces + klasse + titel) en terugzetten | 1 |
| 6 | Wallpaper per monitor + diashow | COM `IDesktopWallpaper` (SetWallpaper per monitor-id) | 1 |
| 7 | Mouse Management | cursor laten doorlopen langs schermranden, niet blijven haken op ongelijke randen (`WH_MOUSE_LL`) | 2 |
| 8 | Monitor Fading | gelaagde klik-door overlays (`WS_EX_LAYERED|TRANSPARENT`) over inactieve schermen | 2 |
| 9 | Triggers | WinEvent (venster gemaakt/focus), `WTSRegisterSessionNotification` (ontgrendelen), `GetLastInputInfo` (idle) → functie of script | 2 |
| 10 | Scripted Functions | C#-scripts via Roslyn `CSharpScript` met een kleine API (vensters, monitoren, functies) | 2 |
| 11 | TitleBar Buttons | eigen knopvenster dat de titelbalk van het actieve venster volgt (`EVENT_OBJECT_LOCATIONCHANGE`) | 2 |
| 12 | Desktop Icon Profiles | posities uit `SysListView32` van Explorer (LVM_GET/SETITEMPOSITION via gedeeld geheugen) | 2 |
| 13 | Monitor Configuration + profielen | `QueryDisplayConfig`/`SetDisplayConfig`, resolutie, positie, hoofdscherm | 2 |
| 14 | Multi-Monitor Taskbars | appbar per scherm (`SHAppBarMessage`), vensterlijst per scherm, previews via `DwmRegisterThumbnail` | 3 |
| 15 | Alt+Tab Handler | `WH_KEYBOARD_LL`, eigen schakelaar met filter "alleen dit scherm" | 3 |
| 16 | Monitor Splitting + padding | virtuele schermdelen in eigen logica: functies, snappen, maximaliseren en taakbalk werken per deel | 3 |
| 17 | Multi-Monitor Screen Savers | per scherm een `.scr` in eigen venster (`/p <hwnd>`) of eigen screensaver | 3 |
| 18 | Windows Lock Screen | WinRT `LockScreen.SetImageFileAsync` | 3 |
| 19 | Windows 10/11 Tweaks | registerinstellingen (klassiek contextmenu, lock screen verbergen, Win+X op muispositie) | 3 |
| 20 | Online wallpaperbronnen | API's van open beeldbanken (sleutels in de vault) | 4 |
| 21 | Remote Control | lokale webserver + telefoonpagina met token | 4 |
| 22 | Talen | resx NL/EN | 4 |
| 23 | Easy Administration | stille installer + ADMX-sjabloon | 4 |

## Testen
Pure logica via xUnit. Multi-monitorgedrag via nepmonitoren in de tests; live alleen op de schermen
die op dat moment aan de pc hangen.
