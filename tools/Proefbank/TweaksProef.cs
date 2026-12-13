using Vensterbaas.Kern;

namespace Proefbank;

// Alleen-lezen proef van de Windows-tweaks: leest van elke registertweak de huidige stand op deze pc.
// Het echte register zit achter AlleenLezenRegister, dus elke schrijfpoging zou een fout geven; er wordt niets gezet.
internal static partial class Program
{
    /// <summary>Proefbank --lees-tweaks [uitslag.txt]</summary>
    private static int LeesTweaks(string? uitslag)
    {
        var reg = new AlleenLezenRegister(new EchtRegister());
        var regels = new List<string>();
        int fouten = 0;
        foreach (var t in Tweaks.RegisterTweaks)
        {
            try
            {
                bool aan = t.Lees(reg);
                regels.Add($"{t.Id}: {(aan ? "AAN" : "uit")}{(t.VraagtBeheerder ? " (HKLM, beheerder)" : "")}");
                foreach (var p in t.Raakt)
                {
                    var w = reg.Lees(p.Pad, p.Naam);
                    regels.Add($"  {p}  sleutel={(reg.SleutelBestaat(p.Pad) ? "ja" : "nee")}  waarde={(w is null ? "(geen)" : w is string s ? $"\"{s}\"" : w)}");
                }
            }
            catch (Exception ex) { fouten++; regels.Add($"{t.Id}: FOUT {ex.GetType().Name}: {ex.Message}"); }
        }
        var winx = TweakInstellingen.Laad();
        regels.Add($"{Tweaks.WinX.Id}: {(winx.WinXOpMuis ? "AAN" : "uit")} (Vensterbaas-instelling, sneltoets {winx.WinXSneltoets}, geen register)");
        regels.Add(fouten == 0 ? "UITSLAG: alle registertweaks gelezen zonder fout" : $"UITSLAG: {fouten} fout(en)");
        foreach (var r in regels) Console.WriteLine(r);
        if (uitslag is not null) File.WriteAllLines(uitslag, regels);
        return fouten == 0 ? 0 : 1;
    }
}
