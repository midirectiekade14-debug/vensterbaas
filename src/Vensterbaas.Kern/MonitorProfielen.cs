using System.Text.Json;
using System.Text.Json.Serialization;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.Ccd;

namespace Vensterbaas.Kern;

/// <summary>
/// Gewenste stand van één scherm. MonitorId is het devicepath van de monitor (stabiel per aansluiting en exemplaar).
/// Breedte/Hoogte/X/Y zijn bureaubladmaten in fysieke pixels (al gedraaid); Rotatie in graden (0, 90, 180, 270).
/// </summary>
public sealed record MonitorStand(
    string MonitorId, string Naam, bool Aan,
    int Breedte, int Hoogte, int X, int Y,
    uint VerversTeller, uint VerversNoemer, int Rotatie, bool Hoofdscherm)
{
    [JsonIgnore] public double Verversing => VerversNoemer == 0 ? 0 : (double)VerversTeller / VerversNoemer;

    /// <summary>Beschrijving in de gekozen taal, voor de ballon na opslaan.</summary>
    public string Weergave => Aan
        ? Tekst.T("monitor.stand", Naam, Breedte, Hoogte, Verversing.ToString("0.##"), X, Y) + (Rotatie != 0 ? $" {Rotatie}°" : "") + (Hoofdscherm ? " " + Tekst.T("monitor.hoofdscherm") : "")
        : Tekst.T("monitor.standUit", Naam);

    public override string ToString() =>
        Aan ? $"{Naam}: {Breedte}x{Hoogte} @ {Verversing:0.##} Hz op ({X},{Y}){(Rotatie != 0 ? $" {Rotatie}°" : "")}{(Hoofdscherm ? " hoofdscherm" : "")}"
            : $"{Naam}: uit";
}

public sealed record MonitorProfiel(string Naam, DateTime Opgeslagen, List<MonitorStand> Schermen);

/// <summary>Resultaat van profiel → doelpaden: de in te dienen indeling plus wat er niet lukte.</summary>
public sealed record MonitorDoel(CcdIndeling Indeling, List<string> Overgeslagen);

/// <summary>Monitor Configuration + Monitor Profiles: indeling vastleggen, bewaren en terugzetten via de CCD-API.</summary>
public static class MonitorProfielen
{
    public static string Map => Path.Combine(Instellingen.Map, "monitorprofielen");

    // ---------- pure logica ----------

    public static int Graden(uint ccdRotatie) => ccdRotatie switch { ROTATIE_90 => 90, ROTATIE_180 => 180, ROTATIE_270 => 270, _ => 0 };

    public static uint CcdRotatie(int graden) => (((graden % 360) + 360) % 360) switch { 90 => ROTATIE_90, 180 => ROTATIE_180, 270 => ROTATIE_270, _ => ROTATIE_0 };

    private static bool Gekanteld(int graden) => graden is 90 or 270;

    private static bool Geldig(uint idx, int lengte) => idx != DISPLAYCONFIG_PATH_MODE_IDX_INVALID && idx < lengte;

    private static bool IsActief(in DISPLAYCONFIG_PATH_INFO p) => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;

    /// <summary>
    /// Legt de huidige stand vast uit een QDC_ALL_PATHS-uitlezing. ids[i] = (naam, monitor-id) van het target van pad i, of null.
    /// Actieve paden worden schermen die aan staan; aangesloten monitors zonder actief pad komen erbij als 'uit'.
    /// </summary>
    public static List<MonitorStand> Vastleggen(CcdIndeling alle, IReadOnlyList<(string Naam, string Id)?> ids)
    {
        var uit = new List<MonitorStand>();
        var gezien = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < alle.Paden.Length; i++)
        {
            var p = alle.Paden[i];
            if (!IsActief(p) || ids[i] is not { } n || !Geldig(p.sourceInfo.modeInfoIdx, alle.Modes.Length)) continue;
            if (!gezien.Add(n.Id)) continue; // kloon: hetzelfde scherm maar één keer
            var bron = alle.Modes[p.sourceInfo.modeInfoIdx].sourceMode;
            var ververs = p.targetInfo.refreshRate;
            if (ververs.Denominator == 0 && Geldig(p.targetInfo.modeInfoIdx, alle.Modes.Length))
                ververs = alle.Modes[p.targetInfo.modeInfoIdx].targetMode.targetVideoSignalInfo.vSyncFreq;
            uit.Add(new MonitorStand(n.Id, n.Naam, true, (int)bron.width, (int)bron.height, bron.position.x, bron.position.y,
                ververs.Numerator, ververs.Denominator, Graden(p.targetInfo.rotation), bron.position.x == 0 && bron.position.y == 0));
        }
        for (int i = 0; i < alle.Paden.Length; i++)
        {
            if (alle.Paden[i].targetInfo.targetAvailable == 0 || ids[i] is not { } n || !gezien.Add(n.Id)) continue;
            uit.Add(new MonitorStand(n.Id, n.Naam, false, 0, 0, 0, 0, 0, 0, 0, false));
        }
        return uit;
    }

    /// <summary>
    /// Koppelt de schermen uit een profiel op monitor-id (hoofdletterongevoelig) aan de aanwezige monitors; volgorde telt niet.
    /// Geeft de gekoppelde standen en de standen waarvan de monitor er niet is.
    /// </summary>
    public static (List<MonitorStand> Gekoppeld, List<MonitorStand> Ontbrekend) Koppel(
        IEnumerable<MonitorStand> profiel, IEnumerable<string> aanwezigeIds)
    {
        var aanwezig = new HashSet<string>(aanwezigeIds, StringComparer.OrdinalIgnoreCase);
        var gekoppeld = new List<MonitorStand>();
        var ontbrekend = new List<MonitorStand>();
        var gebruikt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in profiel)
        {
            if (aanwezig.Contains(s.MonitorId) && gebruikt.Add(s.MonitorId)) gekoppeld.Add(s);
            else ontbrekend.Add(s);
        }
        return (gekoppeld, ontbrekend);
    }

    /// <summary>
    /// Zet een profiel om in paden en modes voor SetDisplayConfig(SDC_USE_SUPPLIED_DISPLAY_CONFIG).
    /// alle = QDC_ALL_PATHS-uitlezing, ids[i] = monitor van pad i (of null). Alleen de schermen die aan moeten
    /// komen in de uitvoer; alles wat niet genoemd wordt, gaat uit. Het hoofdscherm komt op (0,0).
    /// </summary>
    public static MonitorDoel Bouw(MonitorProfiel profiel, CcdIndeling alle, IReadOnlyList<(string Naam, string Id)?> ids)
    {
        var overgeslagen = new List<string>();
        var aanwezig = Enumerable.Range(0, alle.Paden.Length)
            .Where(i => alle.Paden[i].targetInfo.targetAvailable != 0 && ids[i] is not null)
            .Select(i => ids[i]!.Value.Id);
        var (gekoppeld, ontbrekend) = Koppel(profiel.Schermen.Where(s => s.Aan), aanwezig);
        foreach (var s in ontbrekend) overgeslagen.Add(Tekst.T("monitor.nietAangesloten", s.Naam));
        if (gekoppeld.Count == 0) throw new MeldingFout("fout.geenSchermAangesloten");

        // Hoofdscherm naar (0,0): alles verschuiven. Zonder aangewezen hoofdscherm het scherm dichtst bij de oorsprong.
        var hoofd = gekoppeld.FirstOrDefault(s => s.Hoofdscherm)
                    ?? gekoppeld.OrderBy(s => Math.Abs((long)s.X) + Math.Abs((long)s.Y)).First();
        int dx = -hoofd.X, dy = -hoofd.Y;

        bool PadVoor(MonitorStand s, int i) =>
            alle.Paden[i].targetInfo.targetAvailable != 0 && ids[i] is { } n && string.Equals(n.Id, s.MonitorId, StringComparison.OrdinalIgnoreCase);
        bool NuActief(MonitorStand s) => Enumerable.Range(0, alle.Paden.Length).Any(i => PadVoor(s, i) && IsActief(alle.Paden[i]));

        var paden = new List<DISPLAYCONFIG_PATH_INFO>();
        var modes = new List<DISPLAYCONFIG_MODE_INFO>();
        var bronnen = new HashSet<(long, uint)>();
        var targets = new HashSet<(long, uint)>();
        // Schermen die nu al aan staan eerst, zodat ze hun huidige bron houden.
        foreach (var s in gekoppeld.OrderByDescending(NuActief))
        {
            int keuze = -1;
            for (int i = 0; i < alle.Paden.Length && keuze < 0; i++)
                if (PadVoor(s, i) && IsActief(alle.Paden[i]) && Vrij(alle.Paden[i])) keuze = i;
            for (int i = 0; i < alle.Paden.Length && keuze < 0; i++)
                if (PadVoor(s, i) && Vrij(alle.Paden[i])) keuze = i;
            if (keuze < 0) { overgeslagen.Add(Tekst.T("monitor.geenVrijeBron", s.Naam)); continue; }

            var oud = alle.Paden[keuze];
            var pad = oud;
            bronnen.Add((oud.sourceInfo.adapterId.AlsGetal, oud.sourceInfo.id));
            targets.Add((oud.targetInfo.adapterId.AlsGetal, oud.targetInfo.id));
            pad.flags = DISPLAYCONFIG_PATH_ACTIVE;
            pad.targetInfo.rotation = CcdRotatie(s.Rotatie);

            // Bronmode: bureaubladmaat en positie.
            bool actief = IsActief(oud);
            var bron = new DISPLAYCONFIG_MODE_INFO
            {
                infoType = MODE_INFO_TYPE_SOURCE, id = oud.sourceInfo.id, adapterId = oud.sourceInfo.adapterId,
            };
            bron.sourceMode.pixelFormat = PIXELFORMAT_32BPP;
            bool oudeBron = actief && Geldig(oud.sourceInfo.modeInfoIdx, alle.Modes.Length);
            if (oudeBron) bron.sourceMode = alle.Modes[oud.sourceInfo.modeInfoIdx].sourceMode;
            var oudeMaat = oudeBron ? Ongedraaid((int)bron.sourceMode.width, (int)bron.sourceMode.height, Graden(oud.targetInfo.rotation)) : (0, 0);
            bron.sourceMode.width = (uint)s.Breedte;
            bron.sourceMode.height = (uint)s.Hoogte;
            bron.sourceMode.position = new POINTL { x = s.X + dx, y = s.Y + dy };
            pad.sourceInfo.modeInfoIdx = (uint)modes.Count;
            modes.Add(bron);

            // Targetmode alleen hergebruiken als resolutie (ongedraaid) en verversing gelijk blijven; anders kiest Windows.
            bool zelfdeMaat = oudeBron && oudeMaat == Ongedraaid(s.Breedte, s.Hoogte, s.Rotatie);
            if (zelfdeMaat && Geldig(oud.targetInfo.modeInfoIdx, alle.Modes.Length)
                && ZelfdeVerversing(alle.Modes[oud.targetInfo.modeInfoIdx].targetMode.targetVideoSignalInfo.vSyncFreq, s))
            {
                pad.targetInfo.modeInfoIdx = (uint)modes.Count;
                modes.Add(alle.Modes[oud.targetInfo.modeInfoIdx]);
            }
            else
            {
                pad.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                pad.targetInfo.refreshRate = new DISPLAYCONFIG_RATIONAL { Numerator = s.VerversTeller, Denominator = s.VerversNoemer };
                pad.targetInfo.scanLineOrdering = s.VerversNoemer == 0 ? SCANLINE_UNSPECIFIED
                    : oud.targetInfo.scanLineOrdering != SCANLINE_UNSPECIFIED ? oud.targetInfo.scanLineOrdering : SCANLINE_PROGRESSIVE;
            }
            paden.Add(pad);
        }
        return new MonitorDoel(new CcdIndeling(paden.ToArray(), modes.ToArray()), overgeslagen);

        bool Vrij(DISPLAYCONFIG_PATH_INFO p) =>
            !bronnen.Contains((p.sourceInfo.adapterId.AlsGetal, p.sourceInfo.id)) && !targets.Contains((p.targetInfo.adapterId.AlsGetal, p.targetInfo.id));
    }

    private static (int, int) Ongedraaid(int b, int h, int graden) => Gekanteld(graden) ? (h, b) : (b, h);

    private static bool ZelfdeVerversing(DISPLAYCONFIG_RATIONAL r, MonitorStand s) =>
        s.VerversNoemer == 0 || r.Denominator == 0
            ? s.VerversNoemer == 0
            : (ulong)r.Numerator * s.VerversNoemer == (ulong)s.VerversTeller * r.Denominator;

    // ---------- bestanden ----------

    public static string Bestand(string naam)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) naam = naam.Replace(c, '_');
        return Path.Combine(Map, naam + ".json");
    }

    public static string NaarJson(MonitorProfiel p) => JsonSerializer.Serialize(p, Instellingen.Json);

    public static MonitorProfiel? UitJson(string json) => JsonSerializer.Deserialize<MonitorProfiel>(json, Instellingen.Json);

    public static void Bewaar(MonitorProfiel p)
    {
        Directory.CreateDirectory(Map);
        var pad = Bestand(p.Naam);
        File.WriteAllText(pad + ".tmp", NaarJson(p));
        File.Move(pad + ".tmp", pad, overwrite: true);
    }

    public static IReadOnlyList<string> Namen() =>
        Directory.Exists(Map)
            ? Directory.GetFiles(Map, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>().OrderBy(n => n).ToList()
            : new List<string>();

    public static MonitorProfiel? Laad(string naam)
    {
        var pad = Bestand(naam);
        return File.Exists(pad) ? UitJson(File.ReadAllText(pad)) : null;
    }

    // ---------- live (leest de echte schermen; zet niets) ----------

    /// <summary>Naam en monitor-id per pad (alleen voor aangesloten targets, één opvraag per target).</summary>
    public static (string Naam, string Id)?[] LeesIds(CcdIndeling alle)
    {
        var cache = new Dictionary<(long, uint), (string, string)?>();
        var uit = new (string Naam, string Id)?[alle.Paden.Length];
        for (int i = 0; i < alle.Paden.Length; i++)
        {
            var t = alle.Paden[i].targetInfo;
            if (t.targetAvailable == 0) continue;
            var sleutel = (t.adapterId.AlsGetal, t.id);
            if (!cache.TryGetValue(sleutel, out var n))
            {
                n = TargetNaam(t.adapterId, t.id) is { } r && r.Id.Length > 0
                    ? (r.Naam.Length > 0 ? r.Naam : $"Scherm {t.id}", r.Id)
                    : null;
                cache[sleutel] = n;
            }
            uit[i] = n;
        }
        return uit;
    }

    /// <summary>Huidige schermindeling als profiel.</summary>
    public static MonitorProfiel Huidig(string naam)
    {
        var alle = Lees(QDC_ALL_PATHS);
        return new MonitorProfiel(naam, DateTime.Now, Vastleggen(alle, LeesIds(alle)));
    }

    /// <summary>Profiel → in te dienen indeling tegen de huidige uitlezing.</summary>
    public static MonitorDoel Doel(MonitorProfiel p)
    {
        var alle = Lees(QDC_ALL_PATHS);
        return Bouw(p, alle, LeesIds(alle));
    }
}
