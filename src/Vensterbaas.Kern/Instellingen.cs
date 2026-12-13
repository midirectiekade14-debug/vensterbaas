using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Vensterbaas.Kern;

public sealed class SneltoetsKoppeling
{
    public string Toetsen { get; set; } = "";
    public string Functie { get; set; } = "";
}

public sealed class SnapInstellingen
{
    public bool Aan { get; set; } = true;
    public int Drempel { get; set; } = 20;
    public bool NaarVensters { get; set; } = true;
    public List<string> NegeerProcessen { get; set; } = new();
}

public sealed class WallpaperScherm
{
    /// <summary>Scherm 1, 2, ... van links naar rechts.</summary>
    public int Scherm { get; set; } = 1;
    /// <summary>Pad naar een afbeelding of een map (diashow), of een online bron: "bing", "wikimedia",
    /// "unsplash:zoekterm", "pexels:zoekterm".</summary>
    public string Bron { get; set; } = "";
}

public sealed class WallpaperInstellingen
{
    public bool Aan { get; set; }
    /// <summary>Midden, Tegels, Uitrekken, Passen, Vullen, Spreiden.</summary>
    public string Positie { get; set; } = "Vullen";
    public int WisselMinuten { get; set; } = 30;
    public bool Willekeurig { get; set; } = true;
    /// <summary>Online bronnen: hoogstens zoveel bestanden per bron, de oudste gaan eruit.</summary>
    public int OnlineMaximum { get; set; } = 30;
    /// <summary>Online bronnen: hoogstens één ophaalpoging per zoveel minuten.</summary>
    public int OnlineVerversMinuten { get; set; } = 180;
    public List<WallpaperScherm> Schermen { get; set; } = new();
}

/// <summary>Muisbeheer: cursor laten doorlopen langs de buitenrand en niet blijven haken op ongelijke randen.</summary>
public sealed class MuisInstellingen
{
    /// <summary>Hoofdschakelaar voor doorlopen; de richtingen hieronder kiezen welke randen meedoen.</summary>
    public bool Wrap { get; set; }
    public bool WrapHorizontaal { get; set; } = true;
    public bool WrapVerticaal { get; set; } = true;
    public bool AntiHaken { get; set; }
}

public sealed class DimInstellingen
{
    public DimStand Stand { get; set; } = DimStand.Uit;
    /// <summary>Dimniveau 0-90 procent.</summary>
    public int Procent { get; set; } = 50;
    /// <summary>Kleur van de overlay als #RRGGBB.</summary>
    public string Kleur { get; set; } = "#000000";
}

public sealed class Instellingen
{
    /// <summary>Taal van de gebruikersinterface: "auto" (Windows-UI-taal), "nl" of "en".</summary>
    public string Taal { get; set; } = "auto";
    public List<SneltoetsKoppeling> Sneltoetsen { get; set; } = new();
    public SnapInstellingen Snappen { get; set; } = new();
    public WallpaperInstellingen Wallpaper { get; set; } = new();
    public List<Trigger> Triggers { get; set; } = new();
    public MuisInstellingen Muis { get; set; } = new();
    public DimInstellingen Dimmen { get; set; } = new();
    public TitelbalkInstellingen Titelbalk { get; set; } = new();
    public AltTabInstellingen AltTab { get; set; } = new();
    public TaakbalkInstellingen Taakbalk { get; set; } = new();
    public SchermbeveiligingInstellingen Schermbeveiliging { get; set; } = new();
    public RemoteInstellingen Remote { get; set; } = new();
    public SplitsInstellingen Splitsen { get; set; } = new();

    /// <summary>Beheerdersbeleid dat over deze instellingen ligt.</summary>
    [JsonIgnore] public Beleid Beleid { get; private set; } = Beleid.Geen;
    private JsonNode? _eigen;
    private IReadOnlyList<string> _vastePaden = Array.Empty<string>();

    /// <summary>Legt het beleid eroverheen; zonder <paramref name="register"/> uit het echte register (alleen lezen).</summary>
    public Instellingen MetBeleid(IBeleidRegister? register = null)
    {
        var beleid = Beleid.Lees(register ?? new EchtBeleidRegister());
        if (register is null) Beleid.Huidig = beleid;
        _eigen = JsonSerializer.SerializeToNode(this, Json);
        _vastePaden = beleid.Toepassen(this);
        Beleid = beleid;
        return this;
    }

    /// <summary>Gegevensmap; VENSTERBAAS_MAP wijst een andere map aan (proefbank, draagbare installatie).</summary>
    public static string Map =>
        Environment.GetEnvironmentVariable("VENSTERBAAS_MAP") is { Length: > 0 } eigen
            ? eigen
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vensterbaas");
    public static string Bestand => Path.Combine(Map, "instellingen.json");

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Instellingen Standaard() => new()
    {
        Sneltoetsen = new()
        {
            new() { Toetsen = "Ctrl+Alt+Left", Functie = "links-helft" },
            new() { Toetsen = "Ctrl+Alt+Right", Functie = "rechts-helft" },
            new() { Toetsen = "Ctrl+Alt+Up", Functie = "maximaal" },
            new() { Toetsen = "Ctrl+Alt+Down", Functie = "centreren" },
            new() { Toetsen = "Ctrl+Alt+NumPad7", Functie = "links-boven" },
            new() { Toetsen = "Ctrl+Alt+NumPad9", Functie = "rechts-boven" },
            new() { Toetsen = "Ctrl+Alt+NumPad1", Functie = "links-onder" },
            new() { Toetsen = "Ctrl+Alt+NumPad3", Functie = "rechts-onder" },
            new() { Toetsen = "Ctrl+Alt+NumPad4", Functie = "linker-derde" },
            new() { Toetsen = "Ctrl+Alt+NumPad5", Functie = "midden-derde" },
            new() { Toetsen = "Ctrl+Alt+NumPad6", Functie = "rechter-derde" },
            new() { Toetsen = "Ctrl+Alt+PageDown", Functie = "volgend-scherm" },
            new() { Toetsen = "Ctrl+Alt+PageUp", Functie = "vorig-scherm" },
            new() { Toetsen = "Ctrl+Alt+Enter", Functie = "over-alle-schermen" },
            new() { Toetsen = "Ctrl+Alt+T", Functie = "altijd-bovenop" },
            new() { Toetsen = "Ctrl+Alt+O", Functie = "transparantie" },
        },
    };

    public static Instellingen Laad(string? pad = null, IBeleidRegister? register = null)
    {
        pad ??= Bestand;
        if (!File.Exists(pad))
        {
            var std = Standaard();
            std.Bewaar(pad);
            return std.MetBeleid(register);
        }
        return (JsonSerializer.Deserialize<Instellingen>(File.ReadAllText(pad), Json) ?? Standaard()).MetBeleid(register);
    }

    public void Bewaar(string? pad = null)
    {
        if (Beleid.Vergrendeld) return;
        pad ??= Bestand;
        Directory.CreateDirectory(Path.GetDirectoryName(pad)!);
        var tmp = pad + ".tmp";
        File.WriteAllText(tmp, _vastePaden.Count == 0
            ? JsonSerializer.Serialize(this, Json)
            : Beleid.ZonderBeleid(this, _eigen!, _vastePaden));
        File.Move(tmp, pad, overwrite: true);
    }
}
