// Voorbeeldscript voor Vensterbaas: zet het doelvenster op 1280x720 (fysieke pixels)
// en centreert het in het werkgebied van zijn scherm. Kleiner scherm? Dan past het venster zich aan.
if (Venster is null)
{
    Log("geen doelvenster");
}
else
{
    var werk = Scherm.VanVenster(Venster.Handle).Werkgebied;
    int breedte = Math.Min(1280, werk.Breedte), hoogte = Math.Min(720, werk.Hoogte);
    Venster.ZetRechthoek(new Rechthoek(werk.Links + (werk.Breedte - breedte) / 2, werk.Boven + (werk.Hoogte - hoogte) / 2, breedte, hoogte));
}
