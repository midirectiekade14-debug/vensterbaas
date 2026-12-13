using System.Diagnostics;
using System.Runtime.InteropServices;
using Vensterbaas.Kern;

namespace Proefbank;

// Proef Desktop Icon Profiles: een eigen proces op het onzichtbare bureaublad toont een ListView (LargeIcon, 6 items).
// Het proefproces leest en zet die items via IconenLijst, dus via de echte cross-process route
// (VirtualAllocEx/ReadProcessMemory/WriteProcessMemory), zonder het bureaublad van de gebruiker te raken.
internal static partial class Program
{
    private const int LVM_SETEXTENDEDLISTVIEWSTYLE = 0x1000 + 54, LVS_EX_SNAPTOGRID = 0x00080000;

    private static readonly Punt[] Startposities =
        { new(10, 10), new(130, 10), new(250, 10), new(10, 130), new(130, 130), new(250, 130) };

    /// <summary>Proefbank --lijst &lt;bestand&gt;: toont twee listviews en schrijft hun handles naar het bestand.</summary>
    private static int ToonLijst(string bestand)
    {
        var f = new Form { Text = "Proef Iconen", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(200, 150, 900, 700) };
        var plaatjes = new ImageList { ImageSize = new Size(32, 32) };
        plaatjes.Images.Add(SystemIcons.Application.ToBitmap());
        var vrij = new ListView { View = View.LargeIcon, AutoArrange = false, LargeImageList = plaatjes, Bounds = new Rectangle(0, 0, 880, 400) };
        var schikken = new ListView { View = View.LargeIcon, AutoArrange = true, LargeImageList = plaatjes, Bounds = new Rectangle(0, 410, 880, 240) };
        f.Controls.Add(vrij); f.Controls.Add(schikken);
        f.Shown += (_, _) =>
        {
            for (int i = 0; i < Startposities.Length; i++)
            {
                var item = vrij.Items.Add($"Icoon {i + 1}", 0);
                item.Position = new Point(Startposities[i].X, Startposities[i].Y);
                schikken.Items.Add($"Geschikt {i + 1}", 0);
            }
            SendMessage(schikken.Handle, LVM_SETEXTENDEDLISTVIEWSTYLE, (IntPtr)LVS_EX_SNAPTOGRID, (IntPtr)LVS_EX_SNAPTOGRID);
            File.WriteAllText(bestand + ".tmp", $"{vrij.Handle.ToInt64()} {schikken.Handle.ToInt64()}");
            File.Move(bestand + ".tmp", bestand, true);
        };
        Application.Run(f);
        return 0;
    }

    private static void ProevenIconen()
    {
        var bestand = Path.Combine(Map, "lijst.txt");
        using var lijstProces = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--lijst \"{bestand}\"") { UseShellExecute = false })!;
        try
        {
            var sw = Stopwatch.StartNew();
            while (!File.Exists(bestand) && sw.ElapsedMilliseconds < 10_000) Thread.Sleep(100);
            if (!File.Exists(bestand)) { Uitslagen.Add(("iconen: testlijst gestart", false, "geen handles")); return; }
            Thread.Sleep(300);
            var h = File.ReadAllText(bestand).Split(' ').Select(s => new IntPtr(long.Parse(s))).ToArray();
            var lijst = new IconenLijst(h[0]);
            Uitslagen.Add(("iconen: ander proces", lijst.ProcesId == (uint)lijstProces.Id && lijst.ProcesId != (uint)Environment.ProcessId,
                $"listview-pid {lijst.ProcesId}, eigen pid {Environment.ProcessId}"));

            // 1. Lezen: 6 namen en de startposities (client + oorsprong = scherm).
            var o = lijst.Oorsprong;
            var gelezen = lijst.Lees();
            var verwacht = Startposities.Select((p, i) => new IconPositie($"Icoon {i + 1}", new Punt(p.X + o.X, p.Y + o.Y))).ToList();
            Uitslagen.Add(("iconen: 6 items gelezen", gelezen.SequenceEqual(verwacht),
                string.Join("; ", gelezen.Select(g => $"{g.Naam}@{g.Positie.X},{g.Positie.Y}"))));
            Uitslagen.Add(("iconen: vlaggen vrije lijst uit", !lijst.AutomatischSchikken && !lijst.UitlijnenOpRaster,
                $"schikken {lijst.AutomatischSchikken}, raster {lijst.UitlijnenOpRaster}"));
            var geschikt = new IconenLijst(h[1]);
            Uitslagen.Add(("iconen: schikken en raster gemeld", geschikt.AutomatischSchikken && geschikt.UitlijnenOpRaster,
                $"schikken {geschikt.AutomatischSchikken}, raster {geschikt.UitlijnenOpRaster}"));

            // 2. Opslaan als JSON in <map>/iconen. Icoon 6 laten we weg (telt straks als nieuw), 'Weg' bestaat niet (ontbrekend).
            var schermen = Scherm.Alle().Select(s => s.Grenzen).ToList();
            var profiel = lijst.Vastleggen("proef iconen", schermen);
            profiel.Iconen.RemoveAll(i => i.Naam == "Icoon 6");
            profiel.Iconen.Add(new IconPositie("Weg", new Punt(o.X + 500, o.Y + 300)));
            Iconen.Bewaar(profiel);
            var geladen = Iconen.Laad("proef iconen");
            Uitslagen.Add(("iconen: profiel als JSON bewaard", File.Exists(Path.Combine(Map, "iconen", "proef iconen.json")) && geladen is not null
                && geladen.Iconen.SequenceEqual(profiel.Iconen), $"{geladen?.Iconen.Count} iconen, {geladen?.Schermen.Count} schermen"));

            // 3. Alles door elkaar schuiven en nagaan dat het echt verschoof.
            var schuif = Enumerable.Range(0, 6).Select(i => new Punt(o.X + 400 + i * 60, o.Y + 200 + (i % 2) * 70)).ToList();
            for (int i = 0; i < 6; i++) lijst.Zet(i, schuif[i]);
            var na = lijst.Lees().Select(l => l.Positie).ToList();
            Uitslagen.Add(("iconen: items verschoven", na.SequenceEqual(schuif), string.Join("; ", na.Select(p => $"{p.X},{p.Y}"))));

            // 4. Terugzetten: 5 terug, icoon 6 blijft staan, 1 nieuw en 1 ontbrekend geteld.
            var u = lijst.Toepassen(geladen!, schermen);
            Uitslagen.Add(("iconen: tellingen", u is { Gezet: 5, Nieuw: 1, Ontbrekend: 1, AutomatischSchikken: false, UitlijnenOpRaster: false }, u.ToString()));
            var terug = lijst.Lees();
            var verwachtTerug = verwacht.Take(5).Append(new IconPositie("Icoon 6", schuif[5])).ToList();
            Uitslagen.Add(("iconen: posities teruggezet", terug.SequenceEqual(verwachtTerug),
                string.Join("; ", terug.Select(g => $"{g.Naam}@{g.Positie.X},{g.Positie.Y}"))));

            // 5. Op dit bureaublad draait geen Explorer: de bureaubladzoeker vindt dus niets (en raakt niets).
            Uitslagen.Add(("iconen: geen Explorer-bureaublad hier", IconenLijst.Bureaublad() is null, ""));
        }
        finally
        {
            try { lijstProces.Kill(); lijstProces.WaitForExit(3000); } catch { }
        }
    }

    /// <summary>Proefbank --lees-bureaublad: alleen lezen van het echte bureaublad (aantal, vlaggen); er wordt niets verplaatst.</summary>
    private static int LeesBureaublad()
    {
        try
        {
            var lijst = IconenLijst.Bureaublad();
            if (lijst is null) { Console.WriteLine("FOUT bureaublad-listview niet gevonden"); return 1; }
            var iconen = lijst.Lees();
            int buiten = iconen.Count(i => !Scherm.Alle().Any(s => s.Grenzen.Links <= i.Positie.X && i.Positie.X < s.Grenzen.Rechts
                && s.Grenzen.Boven <= i.Positie.Y && i.Positie.Y < s.Grenzen.Onder));
            Console.WriteLine($"{(iconen.Count > 0 ? "OK  " : "FOUT")} bureaublad gelezen: {iconen.Count} iconen (LVM_GETITEMCOUNT {lijst.Aantal}), " +
                $"{buiten} buiten de schermen, automatisch schikken {lijst.AutomatischSchikken}, uitlijnen op raster {lijst.UitlijnenOpRaster}");
            return iconen.Count > 0 ? 0 : 1;
        }
        catch (Exception ex) { Console.WriteLine("FOUT " + ex); return 1; }
    }
}
