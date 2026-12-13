// Voorbeeldscript voor Vensterbaas: zet alle vensters van hetzelfde proces als het doelvenster
// naast elkaar in gelijke kolommen op het scherm van het doelvenster (van links naar rechts in hun huidige volgorde).
if (Venster is null)
{
    Log("geen doelvenster");
}
else
{
    var werk = Scherm.VanVenster(Venster.Handle).Werkgebied;
    var lijst = Vensters.Where(v => v.ProcesId == Venster.ProcesId).OrderBy(v => v.Rechthoek.Links).ToList();
    int kolom = werk.Breedte / lijst.Count;
    for (int i = 0; i < lijst.Count; i++)
    {
        int rechts = i == lijst.Count - 1 ? werk.Rechts : werk.Links + (i + 1) * kolom;
        lijst[i].ZetRechthoek(Rechthoek.VanRanden(werk.Links + i * kolom, werk.Boven, rechts, werk.Onder));
    }
    Log($"{lijst.Count} vensters van {Venster.Proces} naast elkaar");
}
