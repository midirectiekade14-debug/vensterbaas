using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Vensterbaas.Kern;

namespace Vensterbaas.App;

/// <summary>Wat de bediening op afstand mag doen; TrayApp levert de echte handelingen (zelfde route als sneltoetsen).</summary>
internal sealed record OpAfstandHandelingen(
    Func<Venster?> Doel,
    Action<string, Venster?> VoerUit,
    Action WallpaperVolgende,
    Func<DimInstellingen> Dimmen,
    Action DimmenHerladen);

/// <summary>
/// Remote Control: kleine HTTP-server (TcpListener, geen URL-ACL of beheerdersrechten nodig) met een telefoonpagina.
/// Standaard uit; standaard alleen 127.0.0.1. Op het LAN alleen na RemoteInstellingen.LanToestaan. Wijzigt nooit firewallregels.
/// </summary>
internal sealed class OpAfstandModule : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpties = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly Func<RemoteInstellingen> _instellingen;
    private readonly Action _bewaar;
    private readonly OpAfstandHandelingen _h;
    private readonly Action<string, ToolTipIcon> _melding;
    private readonly Control _ui = new();
    private readonly RateBegrenzer _rate = new(maxFouten: 10);
    private readonly KoppelCodes _koppel = new();
    private readonly OpAfstandPoort _poort;
    private string? _token;
    private TcpListener? _luisteraar;
    private CancellationTokenSource? _stop;
    private DimStand _laatsteDimStand = DimStand.InactieveSchermen;
    private QrVenster? _qr;

    public OpAfstandModule(Func<RemoteInstellingen> instellingen, Action bewaar, OpAfstandHandelingen h, Action<string, ToolTipIcon> melding)
    {
        _instellingen = instellingen; _bewaar = bewaar; _h = h; _melding = melding;
        _ = _ui.Handle; // handle op de UI-thread, voor BeginInvoke vanaf de serverthreads
        _poort = new OpAfstandPoort(() => _token ??= OpAfstandToken.LaadOfMaak(), _rate, _koppel);
        Herlaad();
    }

    public int? Poort => (_luisteraar?.LocalEndpoint as IPEndPoint)?.Port;

    public void Herlaad()
    {
        Stop();
        var inst = _instellingen();
        if (!inst.Aan) return;
        if (!inst.PoortGeldig)
        {
            Log.Schrijf($"Op afstand: poort {inst.Poort} ongeldig (moet {RemoteInstellingen.MinPoort}-65535 zijn)");
            _melding($"Bediening op afstand: poort {inst.Poort} is ongeldig (gebruik {RemoteInstellingen.MinPoort}-65535).", ToolTipIcon.Warning);
            return;
        }
        _token ??= OpAfstandToken.LaadOfMaak();
        try
        {
            var adres = inst.LanToestaan ? IPAddress.Any : IPAddress.Loopback;
            _luisteraar = new TcpListener(adres, inst.Poort) { ExclusiveAddressUse = true };
            _luisteraar.Start(32);
            _stop = new CancellationTokenSource();
            var tk = _stop.Token;
            var l = _luisteraar;
            _ = Task.Run(() => AccepteerLus(l, tk));
            Log.Schrijf($"Op afstand aan: {adres}:{inst.Poort}{(inst.LanToestaan ? " (LAN)" : " (alleen deze pc)")}");
        }
        catch (Exception ex)
        {
            Log.Schrijf("Op afstand starten mislukt: " + ex.Message);
            _melding("Bediening op afstand kon niet starten: " + ex.Message, ToolTipIcon.Warning);
            Stop();
        }
    }

    private void Stop()
    {
        _stop?.Cancel();
        try { _luisteraar?.Stop(); } catch { /* al dicht */ }
        _luisteraar = null;
        _stop = null;
    }

    private async Task AccepteerLus(TcpListener l, CancellationToken tk)
    {
        while (!tk.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await l.AcceptTcpClientAsync(tk); }
            catch { return; }
            _ = Task.Run(() => Behandel(client, tk));
        }
    }

    private async Task Behandel(TcpClient client, CancellationToken stopTk)
    {
        using var _ = client;
        using var tijd = CancellationTokenSource.CreateLinkedTokenSource(stopTk);
        tijd.CancelAfter(TimeSpan.FromSeconds(10));
        var tk = tijd.Token;
        var stroom = client.GetStream();
        string pad = "?";
        try
        {
            var (methode, doel, headers, rest) = await LeesKop(stroom, tk);
            if (methode is null) { await Antwoord(stroom, 400, "text/plain", "Ongeldige aanvraag", tk); return; }
            pad = doel!;
            if (headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out int lengte) && lengte > 0)
            {
                if (lengte > 4096) { await Antwoord(stroom, 413, "text/plain", "Te groot", tk); return; }
                var buf = new byte[lengte - Math.Min(lengte, rest)];
                for (int gelezen = 0; gelezen < buf.Length;)
                {
                    int n = await stroom.ReadAsync(buf.AsMemory(gelezen), tk);
                    if (n == 0) break;
                    gelezen += n;
                }
            }
            string afzender = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
            var besluit = _poort.Beoordeel(new OpAfstandAanvraag(methode, doel!, headers, afzender), DateTime.UtcNow,
                id => Functies.Zoek(id) is not null,
                naam => Profielen.Namen().Contains(naam, StringComparer.OrdinalIgnoreCase));
            await Uitvoeren(stroom, besluit, doel!, tk);
            Log.Schrijf($"Op afstand: {methode} {Zonder(doel!)} -> {(besluit.Status == 0 ? 200 : besluit.Status)}");
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException)
        {
            // verbinding weg of te traag: niets te melden
        }
        catch (Exception ex) { Log.Schrijf($"Op afstand {Zonder(pad)}: {ex.Message}"); }
    }

    /// <summary>Pad zonder query (de koppelcode staat in de query en hoort niet in het logboek).</summary>
    private static string Zonder(string pad) => pad.Split('?')[0];

    private static async Task<(string? Methode, string? Doel, Dictionary<string, string> Headers, int Over)> LeesKop(NetworkStream s, CancellationToken tk)
    {
        var buf = new byte[8192];
        int lengte = 0, einde = -1;
        while (einde < 0)
        {
            if (lengte == buf.Length) return (null, null, new(), 0);
            int n = await s.ReadAsync(buf.AsMemory(lengte), tk);
            if (n == 0) return (null, null, new(), 0);
            lengte += n;
            for (int i = Math.Max(0, lengte - n - 3); i + 3 < lengte; i++)
                if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n') { einde = i; break; }
        }
        var regels = Encoding.ASCII.GetString(buf, 0, einde).Split("\r\n");
        var eerste = regels[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (eerste.Length != 3 || !eerste[2].StartsWith("HTTP/1.") || !eerste[1].StartsWith('/')) return (null, null, headers, 0);
        foreach (var r in regels.Skip(1))
        {
            int dp = r.IndexOf(':');
            if (dp > 0) headers[r[..dp].Trim()] = r[(dp + 1)..].Trim();
        }
        return (eerste[0], eerste[1], headers, lengte - einde - 4);
    }

    private async Task Uitvoeren(NetworkStream s, OpAfstandBesluit b, string pad, CancellationToken tk)
    {
        switch (b.Status)
        {
            case 303:
                await Antwoord(s, 303, "text/plain", "Gekoppeld", tk,
                    $"Location: {b.Doorsturen}\r\nSet-Cookie: {OpAfstandPoort.CookieNaam}={b.ZetCookie}; HttpOnly; SameSite=Lax; Path=/; Max-Age=31536000\r\n");
                return;
            case 401:
                await Antwoord(s, 401, "text/plain; charset=utf-8", "Niet gekoppeld: kies in Vensterbaas (traymenu) 'Bediening op afstand' > 'Koppel-QR tonen' en scan de code.", tk);
                return;
            case 429:
                await Antwoord(s, 429, "text/plain; charset=utf-8", "Te veel mislukte pogingen; probeer het over een paar minuten opnieuw.", tk, "Retry-After: 300\r\n");
                return;
            case not 0:
                await Antwoord(s, b.Status, "text/plain; charset=utf-8", b.Status switch { 404 => "Onbekende actie", 405 => "Methode niet toegestaan", 403 => "Geweigerd", _ => "Fout" }, tk);
                return;
        }

        var r = b.Route!;
        object? uitslag = r.Actie switch
        {
            OpAfstandActie.Pagina => null,
            OpAfstandActie.Status => await OpUi(Status, tk),
            OpAfstandActie.Functies => await OpUi(() => (object)Functies.AlleMetExtra.Select(f => new { id = f.Id, naam = f.Naam, groep = f.Groep }).ToList(), tk),
            OpAfstandActie.Functie => await OpUi(() => VoerFunctieUit(r.Argument!), tk),
            OpAfstandActie.Profiel => await OpUi(() => LaadProfiel(r.Argument!), tk),
            OpAfstandActie.WallpaperVolgende => await OpUi(() => { _h.WallpaperVolgende(); return (object)new { ok = true }; }, tk),
            OpAfstandActie.MonitorDim => await OpUi(() => Dim(OpAfstandRouter.Query(pad).GetValueOrDefault("aan")), tk),
            _ => null,
        };
        if (r.Actie == OpAfstandActie.Pagina) await Antwoord(s, 200, "text/html; charset=utf-8", Pagina(), tk);
        else await Antwoord(s, 200, "application/json; charset=utf-8", JsonSerializer.Serialize(uitslag, JsonOpties), tk);
    }

    /// <summary>Voert iets uit op de UI-thread (zoals sneltoetsen) en wacht hooguit 5 s op de uitslag.</summary>
    private async Task<object> OpUi(Func<object> werk, CancellationToken tk)
    {
        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.BeginInvoke(() =>
        {
            try { tcs.TrySetResult(werk()); } catch (Exception ex) { tcs.TrySetException(ex); }
        });
        return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), tk);
    }

    private object Status() => new
    {
        versie = Application.ProductVersion,
        schermen = Scherm.Alle().Select(sc => new
        {
            nummer = sc.Nummer, x = sc.Grenzen.Links, y = sc.Grenzen.Boven,
            breedte = sc.Grenzen.Breedte, hoogte = sc.Grenzen.Hoogte, hoofdscherm = sc.Hoofdscherm,
        }).ToList(),
        actiefVenster = Doel()?.Titel,
        dimmen = _h.Dimmen().Stand != DimStand.Uit,
        profielen = Profielen.Namen(),
    };

    /// <summary>
    /// Doelvenster: hetzelfde als bij sneltoetsen; is er geen voorgrondvenster (bureaublad heeft de focus, of
    /// een bureaublad zonder invoer), dan het bovenste appvenster dat niet van Vensterbaas zelf is.
    /// </summary>
    private Venster? Doel()
    {
        var d = _h.Doel();
        if (d is not null) return d;
        uint eigen = (uint)Environment.ProcessId;
        return Venster.AlleAppVensters().FirstOrDefault(v => { Win.GetWindowThreadProcessId(v.Handle, out uint pid); return pid != eigen; });
    }

    private object VoerFunctieUit(string id)
    {
        var doel = Doel();
        _h.VoerUit(id, doel);
        return new { ok = doel is not null, functie = id, venster = doel?.Titel };
    }

    private static object LaadProfiel(string naam)
    {
        var p = Profielen.Laad(naam);
        int n = p is null ? 0 : Profielen.Toepassen(p);
        return new { ok = p is not null, profiel = naam, teruggezet = n, vensters = p?.Vensters.Count ?? 0 };
    }

    private object Dim(string? aan)
    {
        var d = _h.Dimmen();
        bool nu = aan switch { "1" or "true" or "aan" => true, "0" or "false" or "uit" => false, _ => d.Stand == DimStand.Uit };
        if (nu && d.Stand == DimStand.Uit) d.Stand = _laatsteDimStand;
        else if (!nu && d.Stand != DimStand.Uit) { _laatsteDimStand = d.Stand; d.Stand = DimStand.Uit; }
        _bewaar();
        _h.DimmenHerladen();
        return new { ok = true, dimmen = d.Stand != DimStand.Uit, stand = d.Stand.ToString() };
    }

    private static string? _pagina;
    private static string Pagina()
    {
        if (_pagina is not null) return _pagina;
        using var s = typeof(OpAfstandModule).Assembly.GetManifestResourceStream("Vensterbaas.OpAfstandPagina.html")!;
        using var r = new StreamReader(s, Encoding.UTF8);
        return _pagina = r.ReadToEnd();
    }

    private static async Task Antwoord(NetworkStream s, int status, string soort, string tekst, CancellationToken tk, string extra = "")
    {
        var body = Encoding.UTF8.GetBytes(tekst);
        string reden = status switch
        {
            200 => "OK", 303 => "See Other", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found",
            405 => "Method Not Allowed", 413 => "Payload Too Large", 429 => "Too Many Requests", _ => "Error",
        };
        var kop = $"HTTP/1.1 {status} {reden}\r\nContent-Type: {soort}\r\nContent-Length: {body.Length}\r\n" +
                  "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\n" +
                  "Content-Security-Policy: default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'\r\n" +
                  $"Connection: close\r\n{extra}\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(kop), tk);
        await s.WriteAsync(body, tk);
        await s.FlushAsync(tk);
    }

    // ---- Traymenu ----

    public ToolStripMenuItem Menu()
    {
        var inst = _instellingen();
        var menu = new ToolStripMenuItem("Bediening op afstand");
        menu.DropDownItems.Add(new ToolStripMenuItem("Aan", null, (_, _) =>
        {
            inst.Aan = !inst.Aan; _bewaar(); Herlaad();
        }) { Checked = inst.Aan });
        menu.DropDownItems.Add(new ToolStripMenuItem("Bereikbaar via het netwerk (LAN)…", null, (_, _) =>
        {
            if (!inst.LanToestaan)
            {
                var ok = MessageBox.Show(
                    $"Vensterbaas gaat dan luisteren op poort {inst.Poort} van alle netwerkadressen, zodat een telefoon in hetzelfde netwerk " +
                    "kan bedienen (alleen met het token uit de koppel-QR).\n\nWindows Firewall kan daarbij om toestemming vragen; " +
                    "Vensterbaas wijzigt zelf geen firewallregels.\n\nDoorgaan?",
                    "Bediening op afstand", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (ok != DialogResult.Yes) return;
            }
            inst.LanToestaan = !inst.LanToestaan; _bewaar(); Herlaad();
        }) { Checked = inst.LanToestaan });
        menu.DropDownItems.Add(new ToolStripMenuItem("Koppel-QR tonen…", null, (_, _) => ToonQr()) { Enabled = inst.Aan });
        menu.DropDownItems.Add("Token vernieuwen", null, (_, _) =>
        {
            _token = OpAfstandToken.Vernieuw();
            _koppel.WisAlles();
            Log.Schrijf("Op afstand: token vernieuwd");
            _melding("Nieuw token gemaakt: gekoppelde telefoons moeten opnieuw de koppel-QR scannen.", ToolTipIcon.Info);
        });
        menu.DropDownItems.Add(new ToolStripSeparator());
        string stand = !inst.Aan ? "uit" : Poort is { } p ? $"poort {p}, {(inst.LanToestaan ? "via het netwerk" : "alleen deze pc")}" : "niet gestart";
        menu.DropDownItems.Add(new ToolStripMenuItem("Stand: " + stand) { Enabled = false });
        return menu;
    }

    private void ToonQr()
    {
        var inst = _instellingen();
        if (Poort is not { } poort) { _melding("Bediening op afstand staat niet aan.", ToolTipIcon.Warning); return; }
        string host = inst.LanToestaan ? LanAdres() ?? "127.0.0.1" : "127.0.0.1";
        string url = $"http://{host}:{poort}/koppel?code={_koppel.Maak(DateTime.UtcNow)}";
        string uitleg = inst.LanToestaan
            ? "Scan met de camera van je telefoon (zelfde netwerk). De code werkt één keer en 10 minuten. Windows Firewall kan om toestemming vragen."
            : "Alleen bereikbaar op deze pc (127.0.0.1). Zet 'Bereikbaar via het netwerk (LAN)' aan om met een telefoon te koppelen.";
        _qr?.Close();
        _qr = new QrVenster(url, uitleg);
        _qr.FormClosed += (_, _) => _qr = null;
        _qr.Show();
    }

    /// <summary>Eerste privé-IPv4-adres van een actieve netwerkkaart (voor de koppel-URL).</summary>
    private static string? LanAdres()
    {
        var adressen = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .ToList();
        static bool Prive(IPAddress a)
        {
            var b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }
        return (adressen.FirstOrDefault(Prive) ?? adressen.FirstOrDefault())?.ToString();
    }

    public void Dispose()
    {
        Stop();
        _qr?.Close();
        _ui.Dispose();
    }

    private static class Win
    {
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    }
}

/// <summary>Klein venster met de koppel-QR; tekent de modules zelf, schaalt mee met DPI.</summary>
internal sealed class QrVenster : Form
{
    private readonly QrCode _qr;
    private readonly string _uitleg, _url;

    public QrVenster(string url, string uitleg)
    {
        _qr = QrCode.Maak(url);
        _uitleg = uitleg; _url = url;
        Text = "Vensterbaas: koppel-QR";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None; // zelf schalen naar fysieke pixels (DeviceDpi), ook bij wisselen van scherm
        BackColor = Color.White;
        ClientSize = new Size(LogicalToDeviceUnits(380), LogicalToDeviceUnits(530));
        DoubleBuffered = true;
        ResizeRedraw = true; // ook na verschuiven naar een scherm met andere DPI
    }

    /// <summary>Hoogte van het tekstvak onder de code, in fysieke pixels.</summary>
    private int TekstHoogte => LogicalToDeviceUnits(140);

    /// <summary>Tekent het venster met een voorbeeld-URL naar een PNG zonder het te tonen.</summary>
    public static void BewaarBeeld(string pad)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var f = new QrVenster("http://192.168.1.20:47800/koppel?code=AbCdEfGhIjKlMnOpQrStUv",
            "Scan met de camera van je telefoon (zelfde netwerk). De code werkt één keer en 10 minuten. Windows Firewall kan om toestemming vragen.");
        _ = f.Handle;
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
        bmp.Save(pad, System.Drawing.Imaging.ImageFormat.Png);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int rand = LogicalToDeviceUnits(14), urlHoogte = LogicalToDeviceUnits(36);
        int top = ClientSize.Height - TekstHoogte;
        using (var letter = new Font("Segoe UI", LogicalToDeviceUnits(13), GraphicsUnit.Pixel))
            TextRenderer.DrawText(e.Graphics, _uitleg, letter, new Rectangle(rand, top, ClientSize.Width - 2 * rand, TekstHoogte - urlHoogte - rand),
                Color.Black, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
        using (var klein = new Font("Segoe UI", LogicalToDeviceUnits(11), GraphicsUnit.Pixel))
            TextRenderer.DrawText(e.Graphics, _url, klein, new Rectangle(rand, ClientSize.Height - urlHoogte - rand, ClientSize.Width - 2 * rand, urlHoogte),
                Color.DimGray, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left | TextFormatFlags.Top);
        int vak = Math.Min(ClientSize.Width, ClientSize.Height - TekstHoogte);
        int modules = _qr.Maat + 8; // stille zone van 4 modules rondom
        int m = Math.Max(1, vak / modules);
        int x0 = (ClientSize.Width - m * modules) / 2 + 4 * m, y0 = (vak - m * modules) / 2 + 4 * m;
        for (int y = 0; y < _qr.Maat; y++)
            for (int x = 0; x < _qr.Maat; x++)
                if (_qr.Donker(x, y)) e.Graphics.FillRectangle(Brushes.Black, x0 + x * m, y0 + y * m, m, m);
    }
}
