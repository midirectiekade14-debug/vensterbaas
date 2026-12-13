using Vensterbaas.Kern;

namespace Proefbank;

internal static partial class Program
{
    /// <summary>Haalt echt Bing en Wikimedia op naar een tijdelijke gegevensmap, met dezelfde code als de app.
    /// Zet niets als achtergrond: IDesktopWallpaper wordt niet aangeraakt.</summary>
    private static int OnlineWallpaperProef(string? uitslagPad)
    {
        var map = Path.Combine(Path.GetTempPath(), "VensterbaasOnline-" + Environment.ProcessId);
        var regels = new List<string> { "Gegevensmap: " + map };
        var grootste = Scherm.Alle().MaxBy(s => (long)s.Grenzen.Breedte * s.Grenzen.Hoogte)!.Grenzen; // alleen lezen
        regels.Add($"Grootste scherm: {grootste.Breedte}x{grootste.Hoogte}");
        bool alles = true;

        using var ophaler = new OnlineOphaler(map);
        foreach (var naam in new[] { "bing", "wikimedia" })
        {
            var bron = OnlineWallpaper.Lees(naam)!;
            var r = ophaler.Haal(bron, grootste.Breedte, grootste.Hoogte, 2).GetAwaiter().GetResult();
            // Zelfde weg als de diashow: de online bron gedraagt zich als een map.
            var bestanden = Wallpaper.AfbeeldingenIn(OnlineWallpaper.LokaleBron(naam, map));
            regels.Add($"{naam}: {r.Nieuw} nieuw, {bestanden.Count} in cache{(r.Melding is null ? "" : ", melding: " + r.Melding)}");
            bool ok = bestanden.Count >= 1;
            foreach (var b in bestanden)
            {
                using var beeld = Image.FromFile(b);
                var v = OnlineWallpaper.Vermelding(b);
                regels.Add($"  {Path.GetFileName(b)}: {beeld.Width}x{beeld.Height}, {new FileInfo(b).Length / 1024} kB");
                regels.Add(v is null ? "  GEEN bronvermelding" : $"    titel: {v.Titel} | maker: {v.Maker} | licentie: {v.Licentie} | link: {v.Link}");
                ok &= v is { Titel.Length: > 0, Link.Length: > 0 };
            }
            // Tweede keer direct erna: niet aan de beurt, dus geen nieuwe aanvraag vanuit de app.
            ok &= !ophaler.AanDeBeurt(bron, TimeSpan.FromMinutes(180));
            regels.Add($"  {(ok ? "OK" : "FOUT")}");
            alles &= ok;
        }
        foreach (var naam in new[] { "unsplash:bergen", "pexels:bergen" })
        {
            var bron = OnlineWallpaper.Lees(naam)!;
            regels.Add($"{naam}: sleutel {(ophaler.HeeftSleutel(bron) ? "aanwezig (niet opgehaald in deze proef)" : "ontbreekt -> " + OnlineOphaler.GeenSleutelMelding(bron))}");
        }
        regels.Add(alles ? "GESLAAGD" : "MISLUKT");
        foreach (var regel in regels) Console.WriteLine(regel);
        if (uitslagPad is not null) File.WriteAllLines(uitslagPad, regels);
        return alles ? 0 : 1;
    }
}
