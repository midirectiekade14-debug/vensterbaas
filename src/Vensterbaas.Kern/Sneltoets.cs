using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.Kern;

/// <summary>Toetscombinatie als tekst, bijvoorbeeld "Ctrl+Alt+Left" of "Win+Shift+PageDown".</summary>
public readonly record struct Sneltoets(uint Modifiers, Keys Toets)
{
    public static bool TryParse(string tekst, out Sneltoets sneltoets)
    {
        sneltoets = default;
        if (string.IsNullOrWhiteSpace(tekst)) return false;
        uint mods = 0;
        Keys? toets = null;
        foreach (var deelRuw in tekst.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string deel = deelRuw.ToLowerInvariant();
            switch (deel)
            {
                case "ctrl": case "control": mods |= MOD_CONTROL; continue;
                case "alt": mods |= MOD_ALT; continue;
                case "shift": mods |= MOD_SHIFT; continue;
                case "win": case "windows": mods |= MOD_WIN; continue;
            }
            if (toets is not null) return false; // twee gewone toetsen
            toets = ParseToets(deelRuw);
            if (toets is null) return false;
        }
        if (toets is null || mods == 0) return false;
        sneltoets = new Sneltoets(mods, toets.Value);
        return true;
    }

    private static Keys? ParseToets(string s)
    {
        if (s.Length == 1 && char.IsDigit(s[0])) return Keys.D0 + (s[0] - '0');
        if (Enum.TryParse<Keys>(s, ignoreCase: true, out var k) && k != Keys.None
            && (k & Keys.Modifiers) == 0) return k;
        return null;
    }

    public override string ToString()
    {
        var delen = new List<string>();
        if ((Modifiers & MOD_CONTROL) != 0) delen.Add("Ctrl");
        if ((Modifiers & MOD_ALT) != 0) delen.Add("Alt");
        if ((Modifiers & MOD_SHIFT) != 0) delen.Add("Shift");
        if ((Modifiers & MOD_WIN) != 0) delen.Add("Win");
        delen.Add(Toets is >= Keys.D0 and <= Keys.D9 ? ((char)('0' + (Toets - Keys.D0))).ToString() : Toets.ToString());
        return string.Join("+", delen);
    }
}
