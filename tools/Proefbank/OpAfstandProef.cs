using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Vensterbaas.Kern;

namespace Proefbank;

// Remote Control: de HTTP-server van Vensterbaas op 127.0.0.1 (nooit LAN in de proef), met een testvenster op het onzichtbare bureaublad.
internal static partial class Program
{
    /// <summary>Vrije poort op 127.0.0.1 (de app krijgt die via instellingen.json).</summary>
    private static int VrijePoort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    /// <summary>Proefbank --qr-png "tekst" pad.png: koppel-QR als afbeelding (om met een losse decoder na te lezen).</summary>
    private static int QrPng(string tekst, string pad)
    {
        var q = QrCode.Maak(tekst);
        const int m = 8;
        using var bmp = new Bitmap((q.Maat + 8) * m, (q.Maat + 8) * m);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            for (int y = 0; y < q.Maat; y++)
                for (int x = 0; x < q.Maat; x++)
                    if (q.Donker(x, y)) g.FillRectangle(Brushes.Black, (x + 4) * m, (y + 4) * m, m, m);
        }
        bmp.Save(pad, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine($"versie {q.Versie}, masker {q.Masker}, {q.Maat}x{q.Maat}");
        return 0;
    }

    /// <summary>Stuurt een aanvraag en blijft intussen berichten pompen (de app verplaatst vensters van dit proces).</summary>
    private static (int Status, string Tekst) Http(HttpClient c, string methode, string pad, string? token, string? cookie = null)
    {
        var req = new HttpRequestMessage(new HttpMethod(methode), pad);
        if (token is not null) req.Headers.Add("X-Vensterbaas-Token", token);
        if (cookie is not null) req.Headers.Add("Cookie", cookie);
        var t = c.SendAsync(req);
        var sw = Stopwatch.StartNew();
        while (!t.IsCompleted && sw.ElapsedMilliseconds < 15000) { Application.DoEvents(); Thread.Sleep(10); }
        if (!t.IsCompleted) return (-1, "tijd op");
        if (t.IsFaulted) return (-2, t.Exception!.GetBaseException().Message);
        using var r = t.Result;
        var tekst = r.Content.ReadAsStringAsync();
        while (!tekst.IsCompleted) { Application.DoEvents(); Thread.Sleep(5); }
        return ((int)r.StatusCode, tekst.Result);
    }

    private static void ProefOpAfstand()
    {
        var inst = Instellingen.Laad(Path.Combine(Instellingen.Map, "instellingen.json"));
        int poort = inst.Remote.Poort;
        string tokenPad = Path.Combine(Instellingen.Map, "opafstand-token.txt");
        bool tokenEr = WachtOp(() => File.Exists(tokenPad), 3000);
        Uitslagen.Add(("op afstand: token in gegevensmap", tokenEr && File.ReadAllText(tokenPad).Trim().Length == 43, tokenEr ? "43 tekens base64url" : "geen tokenbestand"));
        if (!tokenEr) return;
        string token = File.ReadAllText(tokenPad).Trim();

        // Luistert alleen op 127.0.0.1, niet op het LAN.
        var luisteraars = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(e => e.Port == poort).ToList();
        Uitslagen.Add(("op afstand: alleen 127.0.0.1", luisteraars.Count > 0 && luisteraars.All(e => IPAddress.IsLoopback(e.Address)),
            string.Join(",", luisteraars.Select(e => e.ToString()))));

        var f = MaakVenster("Proef Op Afstand");
        var v = new Venster(f.Handle);
        using var c = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
            { BaseAddress = new Uri($"http://127.0.0.1:{poort}"), Timeout = TimeSpan.FromSeconds(15) };

        var (s1, _) = Http(c, "GET", "/api/status", null);
        Uitslagen.Add(("op afstand: zonder token 401", s1 == 401, $"status {s1}"));

        var (s2, json) = Http(c, "GET", "/api/status", token);
        bool veldenOk = false;
        string detail = $"status {s2}";
        if (s2 == 200)
        {
            using var d = JsonDocument.Parse(json);
            var w = d.RootElement;
            string versie = w.GetProperty("versie").GetString() ?? "";
            var schermen = w.GetProperty("schermen");
            string? actief = w.GetProperty("actiefVenster").GetString();
            veldenOk = versie.Length > 0 && schermen.GetArrayLength() >= 1 && schermen[0].GetProperty("breedte").GetInt32() > 0 && actief == "Proef Op Afstand";
            detail = $"versie {versie}, {schermen.GetArrayLength()} scherm(en), eerste {schermen[0].GetProperty("breedte").GetInt32()}x{schermen[0].GetProperty("hoogte").GetInt32()}, actief '{actief}'";
        }
        Uitslagen.Add(("op afstand: GET /api/status 200 met velden", s2 == 200 && veldenOk, detail));

        var (s3, functies) = Http(c, "GET", "/api/functies", token);
        var (s3en, functiesEn) = Http(c, "GET", "/api/functies?taal=en", token);
        Uitslagen.Add(("op afstand: /api/functies?taal=en geeft Engelse namen", s3en == 200 && functiesEn.Contains("\"Left half\"") && functiesEn.Contains("\"links-helft\"")
            && functies.Contains("\"Linkerhelft\""), $"status {s3en}"));
        Uitslagen.Add(("op afstand: GET /api/functies", s3 == 200 && functies.Contains("\"links-helft\"") && functies.Contains("script:proef-plaats"),
            $"status {s3}, {functies.Length} tekens, met links-helft en script"));

        var werk = Scherm.VanVenster(f.Handle).Werkgebied;
        var voor = v.Rechthoek;
        var verwacht = Geometrie.Indeel(werk, Indeling.LinkerHelft, voor);
        var (s4, uit4) = Http(c, "POST", "/api/functie/links-helft", token);
        WachtOp(() => v.Rechthoek == verwacht, 2000);
        Uitslagen.Add(("op afstand: POST links-helft verplaatst venster", s4 == 200 && v.Rechthoek == verwacht && voor != verwacht,
            $"status {s4}, voor {voor}, verwacht {verwacht}, kreeg {v.Rechthoek}, {Plat(uit4)}"));

        var (s5, _) = Http(c, "POST", "/api/functie/bestaat-niet", token);
        var (s6, _) = Http(c, "POST", "/api/afsluiten", token);
        var (s7, _) = Http(c, "GET", "/api/functie/links-helft", token);
        var (s8, _) = Http(c, "POST", "/api/profiel/..%2F..%2Finstellingen", token);
        Uitslagen.Add(("op afstand: onbekende actie 404/405", s5 == 404 && s6 == 404 && s7 == 405 && s8 == 404,
            $"onbekende functie {s5}, onbekend pad {s6}, GET op POST-actie {s7}, pad-truc {s8}"));

        var (s9, pagina) = Http(c, "GET", "/", null, "vb_token=" + token);
        bool geenCdn = !pagina.Contains("<script src", StringComparison.OrdinalIgnoreCase) && !pagina.Contains("https://") && !pagina.Contains("<link", StringComparison.OrdinalIgnoreCase);
        Uitslagen.Add(("op afstand: telefoonpagina met cookie, geen CDN", s9 == 200 && pagina.Contains("/api/functie/") && geenCdn, $"status {s9}, {pagina.Length} tekens"));
        var (s10, _) = Http(c, "POST", "/api/functie/links-helft", null, "vb_token=" + token);
        Uitslagen.Add(("op afstand: POST met alleen cookie zonder eigen header 403", s10 == 403, $"status {s10}"));

        // Rate-limit als laatste: 127.0.0.1 is daarna 5 minuten geblokkeerd.
        var reeks = Enumerable.Range(0, 20).Select(i => Http(c, "GET", "/api/status", "fout-token-" + i).Status).ToList();
        var (s11, _) = Http(c, "GET", "/api/status", token);
        Uitslagen.Add(("op afstand: 20 foute tokens -> rate-limit", reeks.Take(8).All(s => s == 401) && reeks.Skip(9).All(s => s == 429) && s11 == 429,
            $"{reeks.Count(s => s == 401)}x401, {reeks.Count(s => s == 429)}x429, daarna goed token {s11}"));

        string log = LogTekst();
        Uitslagen.Add(("op afstand: token niet in logboek", !log.Contains(token) && log.Contains("Op afstand aan: 127.0.0.1"),
            "log bevat startregel, geen token"));
        f.Close();
        Pomp(300);
    }
}
