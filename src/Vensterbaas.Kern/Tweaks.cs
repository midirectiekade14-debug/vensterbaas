using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Vensterbaas.Kern;

/// <summary>Soort registerwaarde die een tweak schrijft.</summary>
public enum RegisterSoort { Tekst, Dword }

/// <summary>
/// Registerlaag achter een interface, zodat alle tweaklogica op een nep-register te testen is.
/// Paden beginnen met de hoofdsleutel ("HKCU\..." of "HKLM\..."); naam "" is de standaardwaarde.
/// </summary>
public interface IRegister
{
    bool SleutelBestaat(string pad);
    /// <summary>Waarde (string of int) of null als die niet bestaat.</summary>
    object? Lees(string pad, string naam);
    void Zet(string pad, string naam, object waarde, RegisterSoort soort);
    void WisWaarde(string pad, string naam);
    /// <summary>Wist de sleutel alleen als die geen waarden en geen subsleutels heeft.</summary>
    bool WisSleutelAlsLeeg(string pad);
}

/// <summary>Eén registerwaarde die een tweak raakt.</summary>
public sealed record RegisterPlek(string Pad, string Naam, RegisterSoort Soort)
{
    public bool IsHklm => Pad.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase);
    public override string ToString() => $@"{Pad}\{(Naam.Length == 0 ? "(Standaard)" : Naam)} [{Soort}]";
}

/// <summary>De oude stand van één registerwaarde, bewaard vóór het zetten.</summary>
public sealed class RegisterOud
{
    public string Tweak { get; set; } = "";
    public string Pad { get; set; } = "";
    public string Naam { get; set; } = "";
    public RegisterSoort Soort { get; set; }
    public bool Bestond { get; set; }
    public string? Tekst { get; set; }
    public int? Dword { get; set; }
    /// <summary>Sleutels die er nog niet waren (van diep naar ondiep); bij terugzetten weer weg als ze leeg zijn.</summary>
    public List<string> NieuweSleutels { get; set; } = new();
}

/// <summary>Inhoud van &lt;gegevensmap&gt;/tweaks-terugzet.json: per waarde alleen de allereerste oude stand.</summary>
public sealed class TerugzetBestand
{
    public List<RegisterOud> Register { get; set; } = new();
    /// <summary>Tweaks zonder register (bijv. Win+X op muispositie): oude aan/uit-stand.</summary>
    public Dictionary<string, bool> Eigen { get; set; } = new();

    private static readonly JsonSerializerOptions Opties = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static string StandaardBestand => Path.Combine(Instellingen.Map, "tweaks-terugzet.json");

    public static TerugzetBestand Laad(string bestand)
    {
        try
        {
            if (File.Exists(bestand))
                return JsonSerializer.Deserialize<TerugzetBestand>(File.ReadAllText(bestand), Opties) ?? new();
        }
        catch (Exception ex) { Log.Schrijf("Terugzetbestand onleesbaar: " + ex.Message); }
        return new();
    }

    public void Bewaar(string bestand)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(bestand)!);
        File.WriteAllText(bestand, JsonSerializer.Serialize(this, Opties));
    }

    /// <summary>Legt de huidige stand van een plek vast, tenzij er al een oude stand voor die plek is (de oorspronkelijke wint).</summary>
    public bool Onthoud(string tweak, RegisterPlek plek, IRegister reg)
    {
        if (Register.Any(o => Zelfde(o, plek))) return false;
        var waarde = reg.Lees(plek.Pad, plek.Naam);
        var oud = new RegisterOud
        {
            Tweak = tweak, Pad = plek.Pad, Naam = plek.Naam, Soort = plek.Soort, Bestond = waarde is not null,
            Tekst = waarde as string, Dword = waarde is int i ? i : null,
        };
        // Welke sleutels moeten worden aangemaakt? Die ruimen we bij terugzetten weer op.
        for (string? p = plek.Pad; p is not null && p.Contains('\\') && !reg.SleutelBestaat(p); p = Ouder(p))
            oud.NieuweSleutels.Add(p);
        Register.Add(oud);
        return true;
    }

    public void OnthoudEigen(string tweak, bool aan) => Eigen.TryAdd(tweak, aan);

    private static bool Zelfde(RegisterOud o, RegisterPlek p) =>
        string.Equals(o.Pad, p.Pad, StringComparison.OrdinalIgnoreCase) && string.Equals(o.Naam, p.Naam, StringComparison.OrdinalIgnoreCase);

    internal static string? Ouder(string pad) { int i = pad.LastIndexOf('\\'); return i > 0 ? pad[..i] : null; }

    /// <summary>Zet de oude standen terug (alleen van de gegeven tweak, of alles bij null) en haalt ze uit het bestand.</summary>
    public List<RegisterOud> ZetTerug(IRegister reg, string? tweak = null, Func<RegisterOud, bool>? filter = null)
    {
        var gedaan = new List<RegisterOud>();
        foreach (var o in Register.Where(o => (tweak is null || o.Tweak == tweak) && (filter?.Invoke(o) ?? true)).ToList())
        {
            if (o.Bestond)
                reg.Zet(o.Pad, o.Naam, o.Soort == RegisterSoort.Dword ? o.Dword ?? 0 : o.Tekst ?? "", o.Soort);
            else
            {
                reg.WisWaarde(o.Pad, o.Naam);
                foreach (var s in o.NieuweSleutels) reg.WisSleutelAlsLeeg(s);
            }
            Register.Remove(o);
            gedaan.Add(o);
        }
        return gedaan;
    }
}

/// <summary>Eén Windows-tweak: los aan/uit te zetten en altijd terug te draaien.</summary>
public abstract class Tweak
{
    public abstract string Id { get; }
    public abstract string Naam { get; }
    public virtual string Uitleg => "";
    /// <summary>Precies de registerwaarden die deze tweak raakt (leeg = geen register).</summary>
    public virtual IReadOnlyList<RegisterPlek> Raakt => Array.Empty<RegisterPlek>();
    public bool VraagtBeheerder => Raakt.Any(p => p.IsHklm);
    public virtual bool VraagtVerkennerHerstart => false;
}

/// <summary>Tweak die bestaat uit vaste registerwaarden: aan = waarden zetten, uit = waarden wissen en lege sleutels opruimen.</summary>
public abstract class RegisterTweak : Tweak
{
    protected abstract IReadOnlyList<(RegisterPlek Plek, object Waarde)> AanWaarden { get; }
    /// <summary>Sleutels die bij uitzetten weg mogen als ze leeg zijn, van diep naar ondiep.</summary>
    protected virtual IReadOnlyList<string> Opruimen => Array.Empty<string>();

    public override IReadOnlyList<RegisterPlek> Raakt => AanWaarden.Select(a => a.Plek).ToList();

    public bool Lees(IRegister reg) => AanWaarden.All(a => Equals(reg.Lees(a.Plek.Pad, a.Plek.Naam), a.Waarde));

    /// <summary>Legt de oude stand van alle geraakte waarden vast (eerste keer wint); daarna het bestand bewaren en pas dan zetten.</summary>
    public void OnthoudOud(IRegister reg, TerugzetBestand terug)
    {
        foreach (var a in AanWaarden) terug.Onthoud(Id, a.Plek, reg);
    }

    /// <summary>Zet aan of uit; de oude stand gaat eerst in het terugzetbestand.</summary>
    public void Zet(IRegister reg, bool aan, TerugzetBestand terug)
    {
        OnthoudOud(reg, terug);
        if (aan)
            foreach (var a in AanWaarden) reg.Zet(a.Plek.Pad, a.Plek.Naam, a.Waarde, a.Plek.Soort);
        else
        {
            foreach (var a in AanWaarden) reg.WisWaarde(a.Plek.Pad, a.Plek.Naam);
            foreach (var s in Opruimen) reg.WisSleutelAlsLeeg(s);
        }
    }
}

/// <summary>Windows 11: het volledige (klassieke) contextmenu in Verkenner in plaats van "Meer opties weergeven".</summary>
public sealed class KlassiekContextmenu : RegisterTweak
{
    public const string Clsid = @"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    public override string Id => "klassiek-contextmenu";
    public override string Naam => "Klassiek contextmenu in Verkenner";
    public override string Uitleg => "Werkt pas na Verkenner herstarten of opnieuw aanmelden.";
    public override bool VraagtVerkennerHerstart => true;
    protected override IReadOnlyList<(RegisterPlek, object)> AanWaarden { get; } =
        new[] { (new RegisterPlek(Clsid + @"\InprocServer32", "", RegisterSoort.Tekst), (object)"") };
    protected override IReadOnlyList<string> Opruimen { get; } = new[] { Clsid + @"\InprocServer32", Clsid };
}

/// <summary>Vergrendelscherm overslaan (beleid NoLockScreen, HKLM: vraagt beheerdersrechten).</summary>
public sealed class VergrendelschermOverslaan : RegisterTweak
{
    public const string Sleutel = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization";
    public override string Id => "vergrendelscherm-overslaan";
    public override string Naam => "Vergrendelscherm overslaan";
    public override string Uitleg => "Beleid NoLockScreen in HKLM: vraagt beheerdersrechten (apart verhoogd hulpproces).";
    protected override IReadOnlyList<(RegisterPlek, object)> AanWaarden { get; } =
        new[] { (new RegisterPlek(Sleutel, "NoLockScreen", RegisterSoort.Dword), (object)1) };
    protected override IReadOnlyList<string> Opruimen { get; } = new[] { Sleutel };
}

/// <summary>Win+X-menu op de muispositie: eigen sneltoets en eigen menu in Vensterbaas, geen register.</summary>
public sealed class WinXOpMuis : Tweak
{
    public override string Id => "winx-op-muis";
    public override string Naam => "Win+X-menu op muispositie";
    public override string Uitleg => "Eigen sneltoets van Vensterbaas opent het snelkoppelingenmenu waar de muis staat.";

    public static bool Lees(TweakInstellingen inst) => inst.WinXOpMuis;

    public void Zet(TweakInstellingen inst, bool aan, TerugzetBestand terug)
    {
        terug.OnthoudEigen(Id, inst.WinXOpMuis);
        inst.WinXOpMuis = aan;
    }
}

/// <summary>Eigen instellingen van de tweaks, in &lt;gegevensmap&gt;/tweaks.json (los van instellingen.json).</summary>
public sealed class TweakInstellingen
{
    public bool WinXOpMuis { get; set; }
    public string WinXSneltoets { get; set; } = "Ctrl+Alt+X";

    public static string Bestand => Path.Combine(Instellingen.Map, "tweaks.json");

    public static TweakInstellingen Laad()
    {
        try { if (File.Exists(Bestand)) return JsonSerializer.Deserialize<TweakInstellingen>(File.ReadAllText(Bestand)) ?? new(); }
        catch (Exception ex) { Log.Schrijf("tweaks.json onleesbaar: " + ex.Message); }
        return new();
    }

    public void Bewaar()
    {
        Directory.CreateDirectory(Instellingen.Map);
        File.WriteAllText(Bestand, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>Eén regel in het eigen Win+X-menu. Lege Programma = scheidingslijn.</summary>
public sealed record WinXItem(string Tekst, string Programma, string Argumenten = "")
{
    /// <summary>Menutekst in de gekozen taal; sleutel "winx." + de Nederlandse tekst.</summary>
    public string Weergave => Tekst == "-" ? Tekst : Vensterbaas.Kern.Tekst.TOf("winx." + Tekst, Tekst);
}

public static class Tweaks
{
    public static readonly KlassiekContextmenu Contextmenu = new();
    public static readonly VergrendelschermOverslaan GeenVergrendelscherm = new();
    public static readonly WinXOpMuis WinX = new();

    public static IReadOnlyList<Tweak> Alle { get; } = new Tweak[] { Contextmenu, GeenVergrendelscherm, WinX };
    public static IReadOnlyList<RegisterTweak> RegisterTweaks => Alle.OfType<RegisterTweak>().ToList();

    public static RegisterTweak? ZoekRegister(string id) => RegisterTweaks.FirstOrDefault(t => t.Id == id);

    /// <summary>Inhoud van het eigen Win+X-menu (zelfde soort snelkoppelingen als het Windows-menu).</summary>
    public static IReadOnlyList<WinXItem> WinXMenu { get; } = new[]
    {
        new WinXItem("Geïnstalleerde apps", "ms-settings:appsfeatures"),
        new WinXItem("Energiebeheer", "ms-settings:powersleep"),
        new WinXItem("Logboeken", "eventvwr.msc"),
        new WinXItem("Systeem", "ms-settings:about"),
        new WinXItem("Apparaatbeheer", "devmgmt.msc"),
        new WinXItem("Netwerkverbindingen", "ms-settings:network"),
        new WinXItem("Schijfbeheer", "diskmgmt.msc"),
        new WinXItem("Computerbeheer", "compmgmt.msc"),
        new WinXItem("Terminal", "wt.exe"),
        new WinXItem("-", ""),
        new WinXItem("Taakbeheer", "taskmgr.exe"),
        new WinXItem("Instellingen", "ms-settings:"),
        new WinXItem("Verkenner", "explorer.exe"),
        new WinXItem("Zoeken", "ms-settings:search"),
        new WinXItem("Uitvoeren", "explorer.exe", "shell:::{2559a1f3-21d7-11d4-bdaf-00c04f60b9f0}"),
        new WinXItem("-", ""),
        new WinXItem("Bureaublad", "explorer.exe", "shell:::{3080F90D-D7AD-11D9-BD98-0000947B0257}"),
    };

    /// <summary>Opdrachtregel voor het verhoogde hulpproces: Vensterbaas.exe --verhoogd-tweak &lt;id&gt; &lt;aan|uit|terug&gt; "&lt;terugzetbestand&gt;".</summary>
    public static string VerhoogdeArgumenten(string id, string actie, string terugzetBestand) =>
        $"--verhoogd-tweak {id} {actie} \"{terugzetBestand}\"";

    /// <summary>
    /// Wat het verhoogde hulpproces doet. Het terugzetbestand is al bijgewerkt door het gewone proces;
    /// bij 'terug' zet het de HKLM-waarden van de tweak terug en bewaart het bestand zonder die regels.
    /// </summary>
    public static int VoerVerhoogdUit(IRegister reg, string id, string actie, string terugzetBestand)
    {
        var tweak = ZoekRegister(id);
        if (tweak is null) return 2;
        var terug = TerugzetBestand.Laad(terugzetBestand);
        switch (actie)
        {
            case "aan": case "uit":
                tweak.OnthoudOud(reg, terug);
                terug.Bewaar(terugzetBestand); // oude waarde staat op schijf vóór het schrijven
                tweak.Zet(reg, actie == "aan", terug);
                break;
            case "terug":
                terug.ZetTerug(reg, id);
                break;
            default: return 2;
        }
        terug.Bewaar(terugzetBestand);
        return 0;
    }
}

/// <summary>Het echte register via Microsoft.Win32.Registry (HKCU en HKLM, 64-bits weergave).</summary>
public sealed class EchtRegister : IRegister
{
    private static (RegistryKey Basis, string Sub) Splits(string pad)
    {
        int i = pad.IndexOf('\\');
        string hoofd = i < 0 ? pad : pad[..i], rest = i < 0 ? "" : pad[(i + 1)..];
        var hive = hoofd.ToUpperInvariant() switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            _ => throw new ArgumentException("Onbekende hoofdsleutel: " + hoofd),
        };
        return (RegistryKey.OpenBaseKey(hive, RegistryView.Registry64), rest);
    }

    public bool SleutelBestaat(string pad)
    {
        var (b, r) = Splits(pad);
        using (b) using (var k = b.OpenSubKey(r)) return k is not null;
    }

    public object? Lees(string pad, string naam)
    {
        var (b, r) = Splits(pad);
        using (b) using (var k = b.OpenSubKey(r))
        {
            if (k is null || !k.GetValueNames().Contains(naam, StringComparer.OrdinalIgnoreCase)) return null;
            return k.GetValue(naam, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
    }

    public void Zet(string pad, string naam, object waarde, RegisterSoort soort)
    {
        var (b, r) = Splits(pad);
        using (b) using (var k = b.CreateSubKey(r, true))
            k.SetValue(naam, waarde, soort == RegisterSoort.Dword ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    public void WisWaarde(string pad, string naam)
    {
        var (b, r) = Splits(pad);
        using (b) using (var k = b.OpenSubKey(r, true)) k?.DeleteValue(naam, false);
    }

    public bool WisSleutelAlsLeeg(string pad)
    {
        var (b, r) = Splits(pad);
        using (b)
        {
            using (var k = b.OpenSubKey(r))
                if (k is null || k.ValueCount > 0 || k.SubKeyCount > 0) return false;
            b.DeleteSubKey(r, false);
            return true;
        }
    }
}

/// <summary>Laat lezen door en weigert elk schrijven: voor de alleen-lezen proef op een echte pc.</summary>
public sealed class AlleenLezenRegister : IRegister
{
    private readonly IRegister _bron;
    public AlleenLezenRegister(IRegister bron) => _bron = bron;
    public bool SleutelBestaat(string pad) => _bron.SleutelBestaat(pad);
    public object? Lees(string pad, string naam) => _bron.Lees(pad, naam);
    public void Zet(string pad, string naam, object waarde, RegisterSoort soort) => throw new InvalidOperationException("alleen lezen");
    public void WisWaarde(string pad, string naam) => throw new InvalidOperationException("alleen lezen");
    public bool WisSleutelAlsLeeg(string pad) => throw new InvalidOperationException("alleen lezen");
}
