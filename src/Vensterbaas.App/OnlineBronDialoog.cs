using Vensterbaas.Kern;

namespace Vensterbaas.App;

/// <summary>Kleine keuzedialoog voor een online achtergrondbron van één scherm.</summary>
internal sealed class OnlineBronDialoog : Form
{
    private static readonly (OnlineSoort Soort, string Naam)[] Keuzes =
    {
        (OnlineSoort.Bing, "Bing: beeld van de dag"),
        (OnlineSoort.Wikimedia, "Wikimedia: Picture of the Day"),
        (OnlineSoort.Unsplash, "Unsplash: zoekterm"),
        (OnlineSoort.Pexels, "Pexels: zoekterm"),
    };

    private readonly ComboBox _bron = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360 };
    private readonly TextBox _term = new() { Width = 360 };
    private readonly Label _uitleg = new() { AutoSize = true, MaximumSize = new Size(360, 0), Margin = new Padding(3, 9, 3, 9) };
    private readonly Button _ok = new() { Text = "Gebruiken", DialogResult = DialogResult.OK, AutoSize = true };

    public OnlineBronDialoog(int scherm, string huidigeBron)
    {
        SuspendLayout();
        Text = $"Online bron voor scherm {scherm}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = MaximizeBox = false;
        TopMost = true;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var knoppen = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        var annuleer = new Button { Text = "Annuleren", DialogResult = DialogResult.Cancel, AutoSize = true };
        knoppen.Controls.Add(annuleer);
        knoppen.Controls.Add(_ok);
        var vlak = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Padding = new Padding(9) };
        vlak.Controls.Add(new Label { Text = "Bron:", AutoSize = true });
        vlak.Controls.Add(_bron);
        vlak.Controls.Add(new Label { Text = "Zoekterm:", AutoSize = true, Margin = new Padding(3, 9, 3, 0) });
        vlak.Controls.Add(_term);
        vlak.Controls.Add(_uitleg);
        vlak.Controls.Add(knoppen);
        Controls.Add(vlak);
        AcceptButton = _ok;
        CancelButton = annuleer;

        foreach (var k in Keuzes) _bron.Items.Add(k.Naam);
        var huidig = OnlineWallpaper.Lees(huidigeBron);
        _bron.SelectedIndex = huidig is null ? 0 : Array.FindIndex(Keuzes, k => k.Soort == huidig.Soort);
        _term.Text = huidig?.Zoekterm ?? "";
        _bron.SelectedIndexChanged += (_, _) => Werkbij();
        _term.TextChanged += (_, _) => Werkbij();
        Werkbij();
        ResumeLayout(true);
    }

    /// <summary>De gekozen bron als instellingentekst, bijvoorbeeld "unsplash:bergen".</summary>
    public string Bron => Gekozen.ToString();

    private OnlineBron Gekozen => new(Keuzes[_bron.SelectedIndex].Soort, _term.Text.Trim());

    private void Werkbij()
    {
        var bron = Gekozen;
        _term.Enabled = bron.VraagtSleutel;
        _ok.Enabled = !bron.VraagtSleutel || bron.Zoekterm.Length > 0;
        var variabele = bron.Soort == OnlineSoort.Unsplash ? OnlineWallpaper.UnsplashVariabele : OnlineWallpaper.PexelsVariabele;
        _uitleg.Text = !bron.VraagtSleutel ? "Geen sleutel nodig. De beelden worden op de achtergrond opgehaald."
            : OnlineWallpaper.Sleutel(bron.Soort, Instellingen.Map) is not null ? "API-sleutel gevonden."
            : $"Geen API-sleutel: deze bron wordt overgeslagen. Zet de omgevingsvariabele {variabele}, of de sleutel in {OnlineWallpaper.SleutelBestand} in de gegevensmap.";
    }
}
