using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Vensterbaas.Kern;

public enum BeleidHive { Machine, Gebruiker }

/// <summary>Leest één waarde onder Software\Policies\Vensterbaas; null als die er niet is. Alleen lezen.</summary>
public interface IBeleidRegister
{
    object? Lees(BeleidHive hive, string naam);
}

public sealed class EchtBeleidRegister : IBeleidRegister
{
    public object? Lees(BeleidHive hive, string naam)
    {
        try
        {
            using var k = (hive == BeleidHive.Machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(Beleid.Sleutel);
            return k?.GetValue(naam);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Schrijf($"Beleid {naam} niet leesbaar: {ex.Message}");
            return null;
        }
    }
}

/// <summary>Functies die de beheerder kan uitschakelen (registerwaarde "Uit" + naam, DWORD 1).</summary>
public enum BeleidFunctie { Snappen, Muisbeheer, Dimmen, Triggers, Scripts, Taakbalk, AltTab, Schermbeveiliging, Tweaks }

/// <summary>Beheerdersbeleid uit het register (zie beleid/Vensterbaas.admx). Per waarde: HKLM wint van HKCU wint van instellingen.json.</summary>
public sealed class Beleid
{
    public const string Sleutel = @"Software\Policies\Vensterbaas";
    public const string ScriptsVerbiedenWaarde = "ScriptsVerbieden";
    public const string WallpaperMapWaarde = "WallpaperMap";
    public const string VergrendelenWaarde = "InstellingenVergrendelen";
    public const string Tooltip = "Vastgelegd door beheerder";

    public static string WaardeNaam(BeleidFunctie f) => "Uit" + f;

    private readonly HashSet<BeleidFunctie> _uit = new();

    public bool ScriptsVerboden { get; private set; }
    public string? WallpaperMap { get; private set; }
    public bool Vergrendeld { get; private set; }

    public bool Uit(BeleidFunctie f) => _uit.Contains(f);
    public bool ScriptsGeblokkeerd => ScriptsVerboden || Uit(BeleidFunctie.Scripts);

    public static Beleid Geen { get; } = new();

    /// <summary>Het beleid van de laatste keer laden uit het echte register, voor code zonder Instellingen bij de hand.</summary>
    public static Beleid Huidig { get; internal set; } = Geen;

    public static Beleid Lees(IBeleidRegister register)
    {
        // Een waarde van het verkeerde type telt als afwezig.
        object? Eerste(string naam, Func<object, bool> geldig)
        {
            foreach (var hive in new[] { BeleidHive.Machine, BeleidHive.Gebruiker })
                if (register.Lees(hive, naam) is { } w && geldig(w)) return w;
            return null;
        }
        bool Vlag(string naam) => Eerste(naam, w => w is int) is int i && i != 0;

        var b = new Beleid
        {
            ScriptsVerboden = Vlag(ScriptsVerbiedenWaarde),
            Vergrendeld = Vlag(VergrendelenWaarde),
            WallpaperMap = Eerste(WallpaperMapWaarde, w => w is string s && !string.IsNullOrWhiteSpace(s)) as string,
        };
        foreach (var f in Enum.GetValues<BeleidFunctie>())
            if (Vlag(WaardeNaam(f))) b._uit.Add(f);
        return b;
    }

    /// <summary>Legt het beleid over de instellingen heen en geeft de gewijzigde JSON-paden terug (die worden niet bewaard).</summary>
    public IReadOnlyList<string> Toepassen(Instellingen i)
    {
        var paden = new List<string>();
        if (Uit(BeleidFunctie.Snappen)) { i.Snappen.Aan = false; paden.Add("Snappen.Aan"); }
        if (Uit(BeleidFunctie.Muisbeheer)) { i.Muis.Wrap = i.Muis.AntiHaken = false; paden.Add("Muis.Wrap"); paden.Add("Muis.AntiHaken"); }
        if (Uit(BeleidFunctie.Dimmen)) { i.Dimmen.Stand = DimStand.Uit; paden.Add("Dimmen.Stand"); }
        if (Uit(BeleidFunctie.Triggers)) { i.Triggers = new(); paden.Add("Triggers"); }
        if (Uit(BeleidFunctie.Taakbalk)) { i.Taakbalk.Aan = false; paden.Add("Taakbalk.Aan"); }
        if (Uit(BeleidFunctie.AltTab)) { i.AltTab.Aan = false; paden.Add("AltTab.Aan"); }
        if (Uit(BeleidFunctie.Schermbeveiliging)) { i.Schermbeveiliging.Aan = false; paden.Add("Schermbeveiliging.Aan"); }
        if (WallpaperMap is { } map)
        {
            i.Wallpaper.Aan = true;
            // Elk mogelijk scherm; nummers zonder scherm slaat de achtergrondmodule over.
            i.Wallpaper.Schermen = Enumerable.Range(1, 16).Select(n => new WallpaperScherm { Scherm = n, Bron = map }).ToList();
            paden.Add("Wallpaper.Aan");
            paden.Add("Wallpaper.Schermen");
        }
        return paden;
    }

    /// <summary>De JSON om te bewaren: op de vastgelegde paden staan weer de eigen waarden van de gebruiker.</summary>
    internal static string ZonderBeleid(Instellingen i, JsonNode eigen, IReadOnlyList<string> paden)
    {
        var nu = JsonSerializer.SerializeToNode(i, Instellingen.Json)!;
        foreach (var pad in paden)
        {
            var delen = pad.Split('.');
            JsonNode doel = nu, bron = eigen;
            foreach (var d in delen[..^1]) { doel = doel[d]!; bron = bron[d]!; }
            doel[delen[^1]] = bron[delen[^1]]?.DeepClone();
        }
        return nu.ToJsonString(Instellingen.Json);
    }

    /// <summary>
    /// Ligt dit traymenu-item (op zijn tekst) vast? Vergrendelen raakt alles wat instellingen.json wijzigt;
    /// een uitgeschakelde functie of vaste wallpapermap alleen de eigen items.
    /// </summary>
    public bool Vast(string menuTekst)
    {
        if (menuTekst.StartsWith("Kies map voor scherm", StringComparison.Ordinal) || menuTekst.StartsWith("Online bron voor scherm", StringComparison.Ordinal) || menuTekst == "Diashow aan")
            return Vergrendeld || WallpaperMap is not null;
        return menuTekst switch
        {
            "Window snapping" => Vergrendeld || Uit(BeleidFunctie.Snappen),
            "Muisbeheer" => Vergrendeld || Uit(BeleidFunctie.Muisbeheer),
            "Schermen dimmen" => Vergrendeld || Uit(BeleidFunctie.Dimmen),
            "Alt+Tab-wisselaar" => Vergrendeld || Uit(BeleidFunctie.AltTab),
            "Taakbalk per scherm" => Vergrendeld || Uit(BeleidFunctie.Taakbalk),
            "Schermbeveiliging" => Uit(BeleidFunctie.Schermbeveiliging),
            "Windows-tweaks" => Vergrendeld || Uit(BeleidFunctie.Tweaks),
            "Vergrendelscherm" or "Scherm splitsen" or "Bediening op afstand" => Vergrendeld,
            "Scripts" => ScriptsGeblokkeerd,
            "Titelbalkknoppen" or "Instellingen openen (JSON)" => Vergrendeld,
            _ => false,
        };
    }
}
