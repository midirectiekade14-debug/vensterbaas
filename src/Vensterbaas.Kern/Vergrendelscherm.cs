using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vensterbaas.Kern;

public enum VergrendelKleur { Geen, Grijswaarden, Sepia }
public enum VergrendelPositie { Vullen, Passen }

/// <summary>Instellingen van het vergrendelscherm, in &lt;gegevensmap&gt;/vergrendelscherm.json (los van instellingen.json).</summary>
public sealed class VergrendelInstellingen
{
    /// <summary>Bestand of map; bij een map wisselt de afbeelding.</summary>
    public string Bron { get; set; } = "";
    public VergrendelKleur Kleur { get; set; } = VergrendelKleur.Geen;
    public VergrendelPositie Positie { get; set; } = VergrendelPositie.Vullen;
    /// <summary>0 = niet vanzelf wisselen.</summary>
    public int WisselMinuten { get; set; }
    public bool Willekeurig { get; set; } = true;
    /// <summary>Laatst gebruikte bronafbeelding (voor 'volgende').</summary>
    public string? Huidig { get; set; }

    private static readonly JsonSerializerOptions Opties = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static string Bestand => Path.Combine(Instellingen.Map, "vergrendelscherm.json");

    public static VergrendelInstellingen Laad()
    {
        try { if (File.Exists(Bestand)) return JsonSerializer.Deserialize<VergrendelInstellingen>(File.ReadAllText(Bestand), Opties) ?? new(); }
        catch (Exception ex) { Log.Schrijf("vergrendelscherm.json onleesbaar: " + ex.Message); }
        return new();
    }

    public void Bewaar()
    {
        Directory.CreateDirectory(Instellingen.Map);
        File.WriteAllText(Bestand, JsonSerializer.Serialize(this, Opties));
    }
}

/// <summary>
/// Windows Lock Screen: kiest de afbeelding, bewerkt hem vooraf zelf (kleur en positie, in fysieke pixels
/// van het hoofdscherm) en schrijft het resultaat naar &lt;gegevensmap&gt;/vergrendelscherm. Het instellen zelf
/// (WinRT LockScreen.SetImageFileAsync) doet de app.
/// </summary>
public static class Vergrendelscherm
{
    public static string Map => Path.Combine(Instellingen.Map, "vergrendelscherm");

    /// <summary>Volgende bronafbeelding uit bestand of map (hergebruikt de achtergrondlogica).</summary>
    public static string? KiesVolgende(VergrendelInstellingen inst, Random rnd) =>
        Wallpaper.Volgende(Wallpaper.AfbeeldingenIn(inst.Bron), inst.Huidig, inst.Willekeurig, rnd);

    /// <summary>Rechthoek waarin de bron getekend wordt: vullen = alles bedekken (midden bijsnijden), passen = alles zichtbaar (rand zwart).</summary>
    public static Rectangle Plaatsing(Size bron, Size doel, VergrendelPositie positie)
    {
        double sx = (double)doel.Width / bron.Width, sy = (double)doel.Height / bron.Height;
        double s = positie == VergrendelPositie.Vullen ? Math.Max(sx, sy) : Math.Min(sx, sy);
        int b = (int)Math.Round(bron.Width * s), h = (int)Math.Round(bron.Height * s);
        return new Rectangle((doel.Width - b) / 2, (doel.Height - h) / 2, b, h);
    }

    /// <summary>Kleurmatrix voor de bewerking, of null bij 'geen'.</summary>
    public static ColorMatrix? Matrix(VergrendelKleur kleur) => kleur switch
    {
        VergrendelKleur.Grijswaarden => new ColorMatrix(new[]
        {
            new[] { 0.299f, 0.299f, 0.299f, 0, 0 },
            new[] { 0.587f, 0.587f, 0.587f, 0, 0 },
            new[] { 0.114f, 0.114f, 0.114f, 0, 0 },
            new[] { 0f, 0, 0, 1, 0 },
            new[] { 0f, 0, 0, 0, 1 },
        }),
        VergrendelKleur.Sepia => new ColorMatrix(new[]
        {
            new[] { 0.393f, 0.349f, 0.272f, 0, 0 },
            new[] { 0.769f, 0.686f, 0.534f, 0, 0 },
            new[] { 0.189f, 0.168f, 0.131f, 0, 0 },
            new[] { 0f, 0, 0, 1, 0 },
            new[] { 0f, 0, 0, 0, 1 },
        }),
        _ => null,
    };

    /// <summary>Bewerkt de bron naar een nieuw beeld van precies <paramref name="doel"/> pixels.</summary>
    public static Bitmap Bewerk(Image bron, Size doel, VergrendelPositie positie, VergrendelKleur kleur)
    {
        var uit = new Bitmap(doel.Width, doel.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(uit);
        g.Clear(Color.Black);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        using var attr = new ImageAttributes();
        attr.SetWrapMode(WrapMode.TileFlipXY); // geen donkere randen bij schalen
        if (Matrix(kleur) is { } m) attr.SetColorMatrix(m);
        var plek = Plaatsing(bron.Size, doel, positie);
        g.SetClip(new Rectangle(Point.Empty, doel));
        g.DrawImage(bron, plek, 0, 0, bron.Width, bron.Height, GraphicsUnit.Pixel, attr);
        return uit;
    }

    /// <summary>
    /// Bewerkt het bronbestand en schrijft een nieuw JPEG-bestand in <paramref name="map"/>; oudere uitvoer wordt opgeruimd.
    /// Elke keer een nieuwe naam, zodat Windows geen oude kopie uit zijn cache toont.
    /// </summary>
    public static string Voorbereid(string bronBestand, Size doel, VergrendelPositie positie, VergrendelKleur kleur, string? map = null)
    {
        map ??= Map;
        Directory.CreateDirectory(map);
        string uitBestand = Path.Combine(map, $"vergrendel-{DateTime.Now:yyyyMMdd-HHmmss-fff}.jpg");
        using (var bron = LaadZonderSlot(bronBestand))
        using (var beeld = Bewerk(bron, doel, positie, kleur))
        {
            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
            beeld.Save(uitBestand, jpeg, p);
        }
        foreach (var oud in Directory.GetFiles(map, "vergrendel-*.jpg").Where(f => !string.Equals(f, uitBestand, StringComparison.OrdinalIgnoreCase)))
            try { File.Delete(oud); } catch { /* mogelijk nog in gebruik door Windows; volgende keer */ }
        return uitBestand;
    }

    /// <summary>Laadt een afbeelding zonder het bestand open te houden en past de EXIF-draaiing toe.</summary>
    public static Bitmap LaadZonderSlot(string bestand)
    {
        using var ms = new MemoryStream(File.ReadAllBytes(bestand));
        using var img = Image.FromStream(ms);
        var bmp = new Bitmap(img);
        const int Orientatie = 0x0112;
        if (img.PropertyIdList.Contains(Orientatie))
        {
            var draai = img.GetPropertyItem(Orientatie)?.Value is { Length: > 0 } v ? v[0] : 1;
            var flip = draai switch
            {
                3 => RotateFlipType.Rotate180FlipNone,
                6 => RotateFlipType.Rotate90FlipNone,
                8 => RotateFlipType.Rotate270FlipNone,
                _ => RotateFlipType.RotateNoneFlipNone,
            };
            if (flip != RotateFlipType.RotateNoneFlipNone) bmp.RotateFlip(flip);
        }
        return bmp;
    }
}
