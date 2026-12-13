using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class AltTabTests
{
    // Z-volgorde (bovenste eerst): A en C op scherm 1, B en D op scherm 2.
    private static readonly AltTabItem A = new(1, "A", 1), B = new(2, "B", 2), C = new(3, "C", 1), D = new(4, "D", 2);
    private static readonly List<AltTabItem> Z = new() { A, B, C, D };
    private static readonly List<int> Schermen = new() { 1, 2 };

    [Fact]
    public void DitScherm_toont_alleen_vensters_van_huidig_scherm_in_z_volgorde()
    {
        var s = new AltTabSessie(Z, AltTabStand.DitScherm, 2, Schermen);
        Assert.Equal(new[] { B, D }, s.Volgorde);
        var p = Assert.Single(s.Panelen);
        Assert.Equal(2, p.Scherm);
        Assert.Equal(new[] { B, D }, p.Items);
    }

    [Fact]
    public void AlleVensters_een_paneel_op_huidig_scherm_met_alles()
    {
        var s = new AltTabSessie(Z, AltTabStand.AlleVensters, 1, Schermen);
        Assert.Equal(Z, s.Volgorde);
        var p = Assert.Single(s.Panelen);
        Assert.Equal(1, p.Scherm);
        Assert.Equal(Z, p.Items);
    }

    [Fact]
    public void AlleSchermenEigen_elk_scherm_eigen_vensters()
    {
        var s = new AltTabSessie(Z, AltTabStand.AlleSchermenEigen, 1, Schermen);
        Assert.Equal(Z, s.Volgorde);
        Assert.Equal(2, s.Panelen.Count);
        Assert.Equal(new[] { A, C }, s.Panelen[0].Items);
        Assert.Equal(new[] { B, D }, s.Panelen[1].Items);
        Assert.Equal(new[] { 1, 2 }, s.Panelen.Select(p => p.Scherm));
    }

    [Fact]
    public void AlleSchermenAlles_elk_scherm_alle_vensters()
    {
        var s = new AltTabSessie(Z, AltTabStand.AlleSchermenAlles, 2, new List<int> { 1, 2, 3 });
        Assert.Equal(3, s.Panelen.Count);
        Assert.All(s.Panelen, p => Assert.Equal(Z, p.Items));
    }

    [Fact]
    public void Begin_zoals_windows()
    {
        var s = new AltTabSessie(Z, AltTabStand.AlleVensters, 1, Schermen);
        s.Begin(AltTabOpdracht.Volgende); Assert.Equal(B, s.Geselecteerd);
        s.Begin(AltTabOpdracht.Vorige); Assert.Equal(D, s.Geselecteerd);
        s.Begin(AltTabOpdracht.Open); Assert.Equal(A, s.Geselecteerd);
    }

    [Fact]
    public void Volgende_en_vorige_met_omloop()
    {
        var s = new AltTabSessie(Z, AltTabStand.AlleVensters, 1, Schermen);
        s.Begin(AltTabOpdracht.Open);
        s.Volgende(); s.Volgende(); Assert.Equal(C, s.Geselecteerd);
        s.Volgende(); s.Volgende(); Assert.Equal(A, s.Geselecteerd); // omloop vooruit
        s.Vorige(); Assert.Equal(D, s.Geselecteerd);                // omloop achteruit
    }

    [Fact]
    public void Een_venster_begin_volgende_blijft_op_dat_venster()
    {
        var s = new AltTabSessie(new List<AltTabItem> { A }, AltTabStand.AlleVensters, 1, Schermen);
        s.Begin(AltTabOpdracht.Volgende); Assert.Equal(A, s.Geselecteerd);
        s.Volgende(); Assert.Equal(A, s.Geselecteerd);
    }

    [Fact]
    public void Leeg_scherm_geeft_geen_selectie_en_gooit_niet()
    {
        var s = new AltTabSessie(Z, AltTabStand.DitScherm, 3, new List<int> { 1, 2, 3 });
        Assert.Empty(s.Volgorde);
        s.Begin(AltTabOpdracht.Vorige); s.Volgende(); s.Vorige();
        Assert.Null(s.Geselecteerd);
        Assert.Empty(Assert.Single(s.Panelen).Items);
    }

    [Theory]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]
    [InlineData(0, 3, -1, 2)]
    [InlineData(5, 3, -7, 1)]
    [InlineData(0, 0, 1, 0)]
    public void Stap_omloop(int huidig, int aantal, int richting, int verwacht) =>
        Assert.Equal(verwacht, AltTab.Stap(huidig, aantal, richting));

    [Theory]
    [InlineData(0, 5, 10, 0)]   // alles past
    [InlineData(0, 20, 5, 0)]
    [InlineData(10, 20, 5, 8)]  // selectie in het midden
    [InlineData(19, 20, 5, 15)] // einde
    public void EersteZichtbaar_houdt_selectie_in_beeld(int sel, int aantal, int max, int verwacht)
    {
        int eerste = AltTab.EersteZichtbaar(sel, aantal, max);
        Assert.Equal(verwacht, eerste);
        Assert.InRange(sel, eerste, eerste + Math.Min(max, aantal) - 1);
    }

    [Fact]
    public void Gecentreerd_in_werkgebied_van_tweede_scherm()
    {
        var werk = new Rechthoek(1920, 0, 2560, 1400);
        Assert.Equal(new Rechthoek(1920 + 640, 500, 1280, 400), AltTab.Gecentreerd(werk, 1280, 400));
        Assert.Equal(werk, AltTab.Gecentreerd(werk, 9999, 9999)); // nooit groter dan het werkgebied
    }

    [Fact]
    public void Hook_alt_tab_slikt_tab_en_opent()
    {
        var b = AltTab.Besluit(HookToets.Tab, omlaag: true, altOmlaag: true, shift: false, ctrlOfWin: false, open: false);
        Assert.Equal(new HookBesluit(true, AltTabOpdracht.Volgende, true), b);
        b = AltTab.Besluit(HookToets.Tab, true, true, shift: true, false, open: true);
        Assert.Equal(new HookBesluit(true, AltTabOpdracht.Vorige, true), b);
    }

    [Fact]
    public void Hook_tab_zonder_alt_of_met_ctrl_gaat_door()
    {
        Assert.Equal(new HookBesluit(false, null, false), AltTab.Besluit(HookToets.Tab, true, altOmlaag: false, false, false, false));
        Assert.Equal(new HookBesluit(false, null, false), AltTab.Besluit(HookToets.Tab, true, true, false, ctrlOfWin: true, false));
    }

    [Fact]
    public void Hook_alt_wordt_nooit_geslikt()
    {
        foreach (bool omlaag in new[] { true, false })
        foreach (bool open in new[] { true, false })
            Assert.False(AltTab.Besluit(HookToets.Alt, omlaag, true, false, false, open).Slikken);
    }

    [Fact]
    public void Hook_alt_los_kiest_alleen_als_open()
    {
        Assert.Equal(new HookBesluit(false, AltTabOpdracht.Kies, false), AltTab.Besluit(HookToets.Alt, false, false, false, false, open: true));
        Assert.Equal(new HookBesluit(false, null, false), AltTab.Besluit(HookToets.Alt, false, false, false, false, open: false));
    }

    [Fact]
    public void Hook_esc_annuleert_alleen_als_open()
    {
        Assert.Equal(new HookBesluit(true, AltTabOpdracht.Annuleer, false), AltTab.Besluit(HookToets.Esc, true, true, false, false, open: true));
        Assert.Equal(new HookBesluit(false, null, false), AltTab.Besluit(HookToets.Esc, true, true, false, false, open: false));
    }

    [Fact]
    public void Instellingen_standaard_uit_en_leesbaar()
    {
        var inst = new Instellingen();
        Assert.False(inst.AltTab.Aan);
        Assert.Equal(AltTabStand.DitScherm, inst.AltTab.Stand);
        var json = JsonSerializer.Serialize(new Instellingen { AltTab = new AltTabInstellingen { Aan = true, Stand = AltTabStand.AlleSchermenEigen } }, Instellingen.Json);
        var terug = JsonSerializer.Deserialize<Instellingen>(json, Instellingen.Json)!;
        Assert.True(terug.AltTab.Aan);
        Assert.Equal(AltTabStand.AlleSchermenEigen, terug.AltTab.Stand);
    }
}
