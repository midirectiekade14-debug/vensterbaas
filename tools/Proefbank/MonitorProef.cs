using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;

namespace Proefbank;

// Proef Monitor Configuration: leest de echte schermindeling en toetst profielen ALLEEN met SDC_VALIDATE.
// Er wordt niets toegepast: Ccd.Toepassen wordt hier nooit aangeroepen.
// Gebruik: Proefbank --monitorproef [uitslagbestand]
internal static partial class Program
{
    private static int MonitorProef(string? uitslagBestand)
    {
        var regels = new List<string>();
        bool alles = true;
        void Meld(bool ok, string naam, string detail)
        {
            alles &= ok;
            regels.Add($"{(ok ? 1 : 0)}\t{Plat(naam)}\t{Plat(detail)}");
            Console.WriteLine($"{(ok ? "OK  " : "FOUT")} {naam}: {detail}");
        }

        try
        {
            var actief = Ccd.Lees(Ccd.QDC_ONLY_ACTIVE_PATHS);
            var alle = Ccd.Lees(Ccd.QDC_ALL_PATHS);
            var ids = MonitorProfielen.LeesIds(alle);
            Meld(actief.Paden.Length > 0, "uitlezen actieve paden", $"{actief.Paden.Length} paden, {actief.Modes.Length} modes; alle paden: {alle.Paden.Length}");
            foreach (var p in actief.Paden)
            {
                var naam = Ccd.TargetNaam(p.targetInfo.adapterId, p.targetInfo.id);
                var bron = actief.Modes[p.sourceInfo.modeInfoIdx].sourceMode;
                Meld(naam is not null, "scherm", $"{naam?.Naam} ({Ccd.BronNaam(p.sourceInfo.adapterId, p.sourceInfo.id)}): {bron.width}x{bron.height} op ({bron.position.x},{bron.position.y}), " +
                    $"{p.targetInfo.refreshRate.Numerator}/{p.targetInfo.refreshRate.Denominator} Hz, rotatie {MonitorProfielen.Graden(p.targetInfo.rotation)}");
            }

            // Terugzet-momentopname (zoals de app die bewaart voor 'Terugzetten') moet geldig zijn.
            // In een externe sessie (RDP) weigert Windows elke meegegeven indeling met 87, ook deze onbewerkte uitlezing.
            bool externeSessie = SystemInformation.TerminalServerSession;
            int basis = Ccd.Valideer(actief);
            Meld(basis == 0, "momentopname valideren", $"SetDisplayConfig(VALIDATE) = {basis}" +
                (basis != 0 && externeSessie ? " (externe sessie: SetDisplayConfig weigert hier elke meegegeven indeling; proef in een consolesessie draaien)" : ""));

            // Huidig profiel → JSON → terug → doelpaden → VALIDATE.
            var huidig = new MonitorProfiel("proef", DateTime.Now, MonitorProfielen.Vastleggen(alle, ids));
            var terug = MonitorProfielen.UitJson(MonitorProfielen.NaarJson(huidig))!;
            Meld(terug.Schermen.SequenceEqual(huidig.Schermen), "profiel heen en terug", string.Join(" | ", terug.Schermen));
            var doel = MonitorProfielen.Bouw(terug, alle, ids);
            int code = Ccd.Valideer(doel.Indeling);
            Meld(code == 0 && doel.Overgeslagen.Count == 0, "huidig profiel valideren",
                $"SetDisplayConfig(VALIDATE) = {code}, {doel.Indeling.Paden.Length} paden, {doel.Indeling.Modes.Length} modes, overgeslagen: {doel.Overgeslagen.Count}");

            // Bewust ongeldig: een resolutie die geen scherm kan (7x5).
            var standen = terug.Schermen.ToList();
            int eerste = standen.FindIndex(s => s.Aan);
            standen[eerste] = standen[eerste] with { Breedte = 7, Hoogte = 5 };
            var fout = MonitorProfielen.Bouw(terug with { Schermen = standen }, alle, ids);
            code = Ccd.Valideer(fout.Indeling);
            Meld(code != 0 && basis == 0, "ongeldige resolutie geweigerd", $"SetDisplayConfig(VALIDATE) = {code}{(basis != 0 ? ", telt niet: ook geldige indelingen worden hier geweigerd" : "")}");

            // Bewust ongeldig: overlappende schermen (alleen bij meer dan één actief scherm).
            var aan = terug.Schermen.Where(s => s.Aan).ToList();
            if (aan.Count > 1)
            {
                var overlap = terug.Schermen.Select(s => s.Aan && s != aan[0] ? s with { X = aan[0].X + 10, Y = aan[0].Y + 10 } : s).ToList();
                code = Ccd.Valideer(MonitorProfielen.Bouw(terug with { Schermen = overlap }, alle, ids).Indeling);
                Meld(code != 0 && basis == 0, "overlappende schermen geweigerd", $"SetDisplayConfig(VALIDATE) = {code}");
            }

            // Ontbrekend scherm wordt overgeslagen en gemeld; de rest blijft geldig.
            var metVreemd = terug.Schermen.Append(new MonitorStand(@"\\?\DISPLAY#BESTAATNIET", "Vreemd", true, 1920, 1080, 100000, 0, 60, 1, 0, false)).ToList();
            var doel2 = MonitorProfielen.Bouw(terug with { Schermen = metVreemd }, alle, ids);
            code = Ccd.Valideer(doel2.Indeling);
            Meld(code == 0 && doel2.Overgeslagen.SequenceEqual(new[] { "Vreemd: niet aangesloten" }), "ontbrekend scherm overgeslagen",
                $"VALIDATE = {code}, melding: {string.Join("; ", doel2.Overgeslagen)}");
        }
        catch (Exception ex) { Meld(false, "onverwachte fout", ex.ToString()); }

        if (uitslagBestand is not null) File.WriteAllLines(uitslagBestand, regels);
        Console.WriteLine($"{regels.Count(r => r[0] == '1')}/{regels.Count} geslaagd");
        return alles ? 0 : 1;
    }
}
