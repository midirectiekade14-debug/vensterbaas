namespace Vensterbaas.Kern;

/// <summary>
/// Kleine eigen QR-encoder (ISO/IEC 18004): bytemodus, foutcorrectie M, versie 1 t/m 10 (tot 213 bytes).
/// Genoeg voor een koppel-URL; geen netwerkdienst of pakket nodig.
/// </summary>
public sealed class QrCode
{
    public int Versie { get; }
    public int Maat { get; }
    public int Masker { get; }
    private readonly bool[,] _donker; // [y, x]

    public bool Donker(int x, int y) => _donker[y, x];

    // Per versie (index 1..10) voor niveau M: EC-codewoorden per blok, blokken groep 1, data per blok groep 1, blokken groep 2 (data +1).
    private static readonly int[] EcPerBlok = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
    private static readonly int[] Groep1 = { 0, 1, 1, 1, 2, 2, 4, 4, 2, 3, 4 };
    private static readonly int[] Data1 = { 0, 16, 28, 44, 32, 43, 27, 31, 38, 36, 43 };
    private static readonly int[] Groep2 = { 0, 0, 0, 0, 0, 0, 0, 0, 2, 2, 1 };
    private static readonly int[][] Uitlijning =
    {
        Array.Empty<int>(), Array.Empty<int>(), new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 },
        new[] { 6, 34 }, new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 },
    };

    public static int DataCapaciteit(int versie) => Groep1[versie] * Data1[versie] + Groep2[versie] * (Data1[versie] + 1);

    private QrCode(int versie, bool[,] donker, int masker)
    {
        Versie = versie; Maat = donker.GetLength(0); _donker = donker; Masker = masker;
    }

    public static QrCode Maak(string tekst) => Maak(System.Text.Encoding.UTF8.GetBytes(tekst));

    public static QrCode Maak(byte[] data)
    {
        int versie = 1;
        while (versie <= 10 && 4 + (versie < 10 ? 8 : 16) + data.Length * 8 > DataCapaciteit(versie) * 8) versie++;
        if (versie > 10) throw new ArgumentException($"Tekst te lang voor QR versie 10 ({data.Length} bytes).");

        var codewoorden = Interleave(versie, DataCodewoorden(versie, data));
        int maat = 17 + 4 * versie;
        QrCode? beste = null;
        int besteStraf = int.MaxValue;
        for (int m = 0; m < 8; m++)
        {
            var (raster, functie) = Basis(versie);
            PlaatsData(raster, functie, codewoorden);
            PasMaskerToe(raster, functie, m);
            ZetFormaat(raster, functie, m);
            int straf = Strafpunten(raster);
            if (straf < besteStraf) { besteStraf = straf; beste = new QrCode(versie, raster, m); }
        }
        return beste!;
    }

    internal static byte[] DataCodewoorden(int versie, byte[] data)
    {
        int cap = DataCapaciteit(versie);
        var bits = new List<bool>();
        void Voeg(int waarde, int aantal) { for (int i = aantal - 1; i >= 0; i--) bits.Add(((waarde >> i) & 1) != 0); }
        Voeg(0b0100, 4);
        Voeg(data.Length, versie < 10 ? 8 : 16);
        foreach (var b in data) Voeg(b, 8);
        Voeg(0, Math.Min(4, cap * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        var uit = new List<byte>();
        for (int i = 0; i < bits.Count; i += 8)
        {
            int b = 0;
            for (int j = 0; j < 8; j++) b = (b << 1) | (bits[i + j] ? 1 : 0);
            uit.Add((byte)b);
        }
        for (bool ec = true; uit.Count < cap; ec = !ec) uit.Add(ec ? (byte)0xEC : (byte)0x11);
        return uit.ToArray();
    }

    private static byte[] Interleave(int versie, byte[] data)
    {
        int ec = EcPerBlok[versie];
        var deler = RsDeler(ec);
        var blokken = new List<byte[]>();
        var ecBlokken = new List<byte[]>();
        int pos = 0;
        for (int i = 0; i < Groep1[versie] + Groep2[versie]; i++)
        {
            int len = Data1[versie] + (i < Groep1[versie] ? 0 : 1);
            var blok = data[pos..(pos + len)];
            pos += len;
            blokken.Add(blok);
            ecBlokken.Add(RsRest(blok, deler));
        }
        var uit = new List<byte>();
        int max = blokken.Max(b => b.Length);
        for (int i = 0; i < max; i++)
            foreach (var b in blokken) if (i < b.Length) uit.Add(b[i]);
        for (int i = 0; i < ec; i++)
            foreach (var b in ecBlokken) uit.Add(b[i]);
        return uit.ToArray();
    }

    // Reed-Solomon over GF(256) met veelterm 0x11D.
    internal static int GfMaal(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return z;
    }

    public static byte[] RsDeler(int graad)
    {
        var r = new byte[graad];
        r[graad - 1] = 1;
        int wortel = 1;
        for (int i = 0; i < graad; i++)
        {
            for (int j = 0; j < graad; j++)
            {
                r[j] = (byte)GfMaal(r[j], wortel);
                if (j + 1 < graad) r[j] ^= r[j + 1];
            }
            wortel = GfMaal(wortel, 0x02);
        }
        return r;
    }

    public static byte[] RsRest(byte[] data, byte[] deler)
    {
        var r = new byte[deler.Length];
        foreach (var b in data)
        {
            int factor = b ^ r[0];
            Array.Copy(r, 1, r, 0, r.Length - 1);
            r[^1] = 0;
            for (int i = 0; i < r.Length; i++) r[i] ^= (byte)GfMaal(deler[i], factor);
        }
        return r;
    }

    private static (bool[,] Raster, bool[,] Functie) Basis(int versie)
    {
        int n = 17 + 4 * versie;
        var raster = new bool[n, n];
        var functie = new bool[n, n];
        void Zet(int x, int y, bool d) { raster[y, x] = d; functie[y, x] = true; }

        for (int i = 0; i < n; i++) { Zet(6, i, i % 2 == 0); Zet(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (n - 4, 3), (3, n - 4) })
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= n || y >= n) continue;
                    int afstand = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Zet(x, y, afstand != 2 && afstand != 4);
                }
        var pos = Uitlijning[versie];
        for (int i = 0; i < pos.Length; i++)
            for (int j = 0; j < pos.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == pos.Length - 1) || (i == pos.Length - 1 && j == 0)) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        Zet(pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
        ZetFormaat(raster, functie, 0); // reserveert de formaatplekken; per masker opnieuw gezet
        if (versie >= 7)
        {
            int rest = versie;
            for (int i = 0; i < 12; i++) rest = (rest << 1) ^ ((rest >> 11) * 0x1F25);
            int bits = (versie << 12) | rest;
            for (int i = 0; i < 18; i++)
            {
                bool d = ((bits >> i) & 1) != 0;
                int a = n - 11 + i % 3, b = i / 3;
                Zet(a, b, d); Zet(b, a, d);
            }
        }
        return (raster, functie);
    }

    /// <summary>Formaatinformatie (niveau M = 00, plus masker) met BCH(15,5), twee keer geplaatst, plus de vaste donkere module.</summary>
    private static void ZetFormaat(bool[,] raster, bool[,] functie, int masker)
    {
        int n = raster.GetLength(0);
        void Zet(int x, int y, bool d) { raster[y, x] = d; functie[y, x] = true; }
        int data = (0b00 << 3) | masker;
        int rest = data;
        for (int i = 0; i < 10; i++) rest = (rest << 1) ^ ((rest >> 9) * 0x537);
        int bits = ((data << 10) | rest) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;

        for (int i = 0; i <= 5; i++) Zet(8, i, Bit(i));
        Zet(8, 7, Bit(6)); Zet(8, 8, Bit(7)); Zet(7, 8, Bit(8));
        for (int i = 9; i < 15; i++) Zet(14 - i, 8, Bit(i));
        for (int i = 0; i < 8; i++) Zet(n - 1 - i, 8, Bit(i));
        for (int i = 8; i < 15; i++) Zet(8, n - 15 + i, Bit(i));
        Zet(8, n - 8, true);
    }

    private static void PlaatsData(bool[,] raster, bool[,] functie, byte[] data)
    {
        int n = raster.GetLength(0);
        int i = 0;
        for (int rechts = n - 1; rechts >= 1; rechts -= 2)
        {
            if (rechts == 6) rechts = 5;
            for (int v = 0; v < n; v++)
                for (int j = 0; j < 2; j++)
                {
                    int x = rechts - j;
                    bool omhoog = ((rechts + 1) & 2) == 0;
                    int y = omhoog ? n - 1 - v : v;
                    if (functie[y, x] || i >= data.Length * 8) continue;
                    raster[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                    i++;
                }
        }
    }

    private static void PasMaskerToe(bool[,] raster, bool[,] functie, int m)
    {
        int n = raster.GetLength(0);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (functie[y, x]) continue;
                bool omdraaien = m switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                };
                if (omdraaien) raster[y, x] = !raster[y, x];
            }
    }

    /// <summary>Strafpunten volgens de vier regels van de norm (rijen, blokken, vinderpatronen, balans).</summary>
    internal static int Strafpunten(bool[,] r)
    {
        int n = r.GetLength(0), straf = 0;
        for (int richting = 0; richting < 2; richting++)
            for (int a = 0; a < n; a++)
            {
                int run = 1;
                var lijn = new bool[n];
                for (int b = 0; b < n; b++) lijn[b] = richting == 0 ? r[a, b] : r[b, a];
                for (int b = 1; b <= n; b++)
                {
                    if (b < n && lijn[b] == lijn[b - 1]) { run++; continue; }
                    if (run >= 5) straf += 3 + (run - 5);
                    run = 1;
                }
                for (int b = 0; b + 7 <= n; b++)
                {
                    bool patroon = lijn[b] && !lijn[b + 1] && lijn[b + 2] && lijn[b + 3] && lijn[b + 4] && !lijn[b + 5] && lijn[b + 6];
                    if (!patroon) continue;
                    bool LichtBereik(int van, int tot) { for (int k = van; k < tot; k++) if (k >= 0 && k < n && lijn[k]) return false; return true; }
                    if (LichtBereik(b - 4, b) || LichtBereik(b + 7, b + 11)) straf += 40;
                }
            }
        int donker = 0;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (r[y, x]) donker++;
                if (x + 1 < n && y + 1 < n && r[y, x] == r[y, x + 1] && r[y, x] == r[y + 1, x] && r[y, x] == r[y + 1, x + 1]) straf += 3;
            }
        int procent = donker * 100 / (n * n);
        straf += Math.Abs(procent - 50) / 5 * 10;
        return straf;
    }
}
