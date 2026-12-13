namespace Vensterbaas.Kern;

/// <summary>Welke vensters de wisselaar toont, en op welke schermen.</summary>
public enum AltTabStand
{
    /// <summary>Eén wisselaar op het huidige scherm, alleen met de vensters van dat scherm.</summary>
    DitScherm,
    /// <summary>Eén wisselaar op het huidige scherm, met alle vensters.</summary>
    AlleVensters,
    /// <summary>Op elk scherm een wisselaar met de vensters van dat scherm.</summary>
    AlleSchermenEigen,
    /// <summary>Op elk scherm een wisselaar met alle vensters.</summary>
    AlleSchermenAlles,
}

/// <summary>Waar het "huidige scherm" vandaan komt.</summary>
public enum AltTabSchermBron { ActiefVenster, Muis }

/// <summary>Opdrachten aan de wisselaar; ook de wParam van het proefbericht "Vensterbaas.AltTab.Proef".</summary>
public enum AltTabOpdracht
{
    /// <summary>Openen met de selectie op het bovenste venster (alleen proefroute).</summary>
    Open = 0,
    /// <summary>Alt+Tab: openen op het tweede venster, of één verder.</summary>
    Volgende = 1,
    /// <summary>Alt+Shift+Tab: openen op het laatste venster, of één terug.</summary>
    Vorige = 2,
    /// <summary>Alt loslaten: geselecteerde venster activeren en sluiten.</summary>
    Kies = 3,
    /// <summary>Esc: sluiten zonder iets te veranderen.</summary>
    Annuleer = 4,
}

public sealed class AltTabInstellingen
{
    /// <summary>Standaard uit: dan blijft Windows' eigen Alt+Tab ongemoeid.</summary>
    public bool Aan { get; set; }
    public AltTabStand Stand { get; set; } = AltTabStand.DitScherm;
    public AltTabSchermBron SchermVan { get; set; } = AltTabSchermBron.ActiefVenster;
}

/// <summary>Eén venster in de wisselaar. Scherm = schermnummer (1, 2, ... van links naar rechts).</summary>
public sealed record AltTabItem(IntPtr Handle, string Titel, int Scherm);

/// <summary>Wat één wisselaarvenster op één scherm toont.</summary>
public sealed record AltTabPaneel(int Scherm, IReadOnlyList<AltTabItem> Items);

/// <summary>
/// Pure logica van de Alt+Tab-wisselaar: filter per scherm, volgorde en selectie met omloop.
/// Er is één selectie over de gezamenlijke volgorde; elk paneel markeert het geselecteerde venster als het het toont.
/// </summary>
public sealed class AltTabSessie
{
    public IReadOnlyList<AltTabItem> Volgorde { get; }
    public IReadOnlyList<AltTabPaneel> Panelen { get; }
    public int Selectie { get; private set; }

    /// <param name="zVolgorde">Alle appvensters, bovenste eerst.</param>
    /// <param name="stand">Filter en schermkeuze.</param>
    /// <param name="huidigScherm">Scherm van muis of actief venster.</param>
    /// <param name="schermen">Alle schermnummers.</param>
    public AltTabSessie(IReadOnlyList<AltTabItem> zVolgorde, AltTabStand stand, int huidigScherm, IReadOnlyList<int> schermen)
    {
        Volgorde = stand == AltTabStand.DitScherm
            ? zVolgorde.Where(i => i.Scherm == huidigScherm).ToList()
            : zVolgorde.ToList();
        Panelen = stand switch
        {
            AltTabStand.DitScherm or AltTabStand.AlleVensters => new[] { new AltTabPaneel(huidigScherm, Volgorde) },
            AltTabStand.AlleSchermenEigen => schermen.Select(s => new AltTabPaneel(s, Volgorde.Where(i => i.Scherm == s).ToList())).ToList(),
            _ => schermen.Select(s => new AltTabPaneel(s, Volgorde)).ToList(),
        };
    }

    public AltTabItem? Geselecteerd => Volgorde.Count == 0 ? null : Volgorde[Selectie];

    /// <summary>Beginselectie zoals Windows: Alt+Tab op het tweede venster, Alt+Shift+Tab op het laatste.</summary>
    public void Begin(AltTabOpdracht opdracht)
    {
        Selectie = opdracht switch
        {
            AltTabOpdracht.Volgende => Math.Min(1, Math.Max(0, Volgorde.Count - 1)),
            AltTabOpdracht.Vorige => Math.Max(0, Volgorde.Count - 1),
            _ => 0,
        };
    }

    public void Volgende() => Selectie = AltTab.Stap(Selectie, Volgorde.Count, +1);
    public void Vorige() => Selectie = AltTab.Stap(Selectie, Volgorde.Count, -1);
}

public static class AltTab
{
    /// <summary>Eén stap vooruit of achteruit met omloop; 0 bij een lege lijst.</summary>
    public static int Stap(int huidig, int aantal, int richting)
    {
        if (aantal <= 0) return 0;
        return ((huidig + richting) % aantal + aantal) % aantal;
    }

    /// <summary>Eerste zichtbare rij als er maar <paramref name="max"/> rijen passen: de selectie blijft in beeld, liefst in het midden.</summary>
    public static int EersteZichtbaar(int selectie, int aantal, int max)
    {
        if (max <= 0 || aantal <= max) return 0;
        int eerste = selectie - max / 2;
        return Math.Clamp(eerste, 0, aantal - max);
    }

    /// <summary>Plaats van een wisselaar van <paramref name="breedte"/> x <paramref name="hoogte"/> midden in een werkgebied, binnen de randen.</summary>
    public static Rechthoek Gecentreerd(Rechthoek werk, int breedte, int hoogte)
    {
        breedte = Math.Min(breedte, werk.Breedte);
        hoogte = Math.Min(hoogte, werk.Hoogte);
        return new Rechthoek(werk.Links + (werk.Breedte - breedte) / 2, werk.Boven + (werk.Hoogte - hoogte) / 2, breedte, hoogte);
    }

    /// <summary>
    /// Beslissing van de toetsenbordhook, zonder Win32: wat te doen met één toetsgebeurtenis.
    /// De hook slikt alleen Tab (met Alt, zonder Ctrl/Win) en Esc (terwijl de wisselaar open is), nooit Alt zelf,
    /// zodat Alt nooit "vast" kan blijven staan.
    /// </summary>
    public static HookBesluit Besluit(HookToets toets, bool omlaag, bool altOmlaag, bool shift, bool ctrlOfWin, bool open)
    {
        switch (toets)
        {
            case HookToets.Tab when omlaag && altOmlaag && !ctrlOfWin:
                return new HookBesluit(true, shift ? AltTabOpdracht.Vorige : AltTabOpdracht.Volgende, true);
            case HookToets.Tab when !omlaag && open:
                return new HookBesluit(true, null, true);
            case HookToets.Esc when open:
                return new HookBesluit(true, omlaag ? AltTabOpdracht.Annuleer : null, !omlaag);
            case HookToets.Alt when !omlaag && open:
                return new HookBesluit(false, AltTabOpdracht.Kies, false);
            default:
                return new HookBesluit(false, null, open);
        }
    }
}

public enum HookToets { Anders, Tab, Esc, Alt }

/// <summary>Slikken = niet doorgeven aan Windows; Opdracht = naar de wisselaar posten; Open = wisselaarstand na deze toets.</summary>
public readonly record struct HookBesluit(bool Slikken, AltTabOpdracht? Opdracht, bool Open);
