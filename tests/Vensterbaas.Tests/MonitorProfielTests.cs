using Xunit;
using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.Ccd;

namespace Vensterbaas.Tests;

public class CcdStructTests
{
    // Maten uit wingdi.h (x64 en x86 gelijk: geen pointers in deze structs).
    [Fact] public void Luid() => Assert.Equal(8, Marshal.SizeOf<LUID>());
    [Fact] public void PadBron() => Assert.Equal(20, Marshal.SizeOf<DISPLAYCONFIG_PATH_SOURCE_INFO>());
    [Fact] public void PadTarget() => Assert.Equal(48, Marshal.SizeOf<DISPLAYCONFIG_PATH_TARGET_INFO>());
    [Fact] public void Pad() => Assert.Equal(72, Marshal.SizeOf<DISPLAYCONFIG_PATH_INFO>());
    [Fact] public void VideoSignaal() => Assert.Equal(48, Marshal.SizeOf<DISPLAYCONFIG_VIDEO_SIGNAL_INFO>());
    [Fact] public void TargetMode() => Assert.Equal(48, Marshal.SizeOf<DISPLAYCONFIG_TARGET_MODE>());
    [Fact] public void BronMode() => Assert.Equal(20, Marshal.SizeOf<DISPLAYCONFIG_SOURCE_MODE>());
    [Fact] public void DesktopImage() => Assert.Equal(40, Marshal.SizeOf<DISPLAYCONFIG_DESKTOP_IMAGE_INFO>());
    [Fact] public void Mode() => Assert.Equal(64, Marshal.SizeOf<DISPLAYCONFIG_MODE_INFO>());
    [Fact] public void Kop() => Assert.Equal(20, Marshal.SizeOf<DISPLAYCONFIG_DEVICE_INFO_HEADER>());
    [Fact] public void TargetNaam() => Assert.Equal(420, Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>());
    [Fact] public void BronNaam() => Assert.Equal(84, Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>());

    [Fact]
    public void Offsets()
    {
        Assert.Equal(20, (int)Marshal.OffsetOf<DISPLAYCONFIG_PATH_INFO>(nameof(DISPLAYCONFIG_PATH_INFO.targetInfo)));
        Assert.Equal(68, (int)Marshal.OffsetOf<DISPLAYCONFIG_PATH_INFO>(nameof(DISPLAYCONFIG_PATH_INFO.flags)));
        Assert.Equal(28, (int)Marshal.OffsetOf<DISPLAYCONFIG_PATH_TARGET_INFO>(nameof(DISPLAYCONFIG_PATH_TARGET_INFO.refreshRate)));
        Assert.Equal(40, (int)Marshal.OffsetOf<DISPLAYCONFIG_PATH_TARGET_INFO>(nameof(DISPLAYCONFIG_PATH_TARGET_INFO.targetAvailable)));
        Assert.Equal(16, (int)Marshal.OffsetOf<DISPLAYCONFIG_MODE_INFO>(nameof(DISPLAYCONFIG_MODE_INFO.targetMode)));
        Assert.Equal(16, (int)Marshal.OffsetOf<DISPLAYCONFIG_MODE_INFO>(nameof(DISPLAYCONFIG_MODE_INFO.sourceMode)));
        Assert.Equal(36, (int)Marshal.OffsetOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(nameof(DISPLAYCONFIG_TARGET_DEVICE_NAME.monitorFriendlyDeviceName)));
        Assert.Equal(164, (int)Marshal.OffsetOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(nameof(DISPLAYCONFIG_TARGET_DEVICE_NAME.monitorDevicePath)));
    }

    [Fact]
    public void LuidHeenEnTerug()
    {
        var l = LUID.Van(0x0000_0001_8000_00F3);
        Assert.Equal(0x800000F3u, l.LowPart);
        Assert.Equal(1, l.HighPart);
        Assert.Equal(0x0000_0001_8000_00F3, l.AlsGetal);
    }
}

public class MonitorProfielTests
{
    private const long Gpu = 0x1234;
    private const string IdA = @"\\?\DISPLAY#AAA1111#5&1&UID100#{e6f07b5f}", IdB = @"\\?\DISPLAY#BBB2222#5&1&UID200#{e6f07b5f}",
        IdC = @"\\?\DISPLAY#CCC3333#5&1&UID300#{e6f07b5f}";

    private static DISPLAYCONFIG_PATH_INFO Pad(uint bron, uint target, bool beschikbaar, bool actief, uint bronIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID,
        uint targetIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID, uint rotatie = ROTATIE_0) => new()
    {
        sourceInfo = new() { adapterId = LUID.Van(Gpu), id = bron, modeInfoIdx = bronIdx },
        targetInfo = new()
        {
            adapterId = LUID.Van(Gpu), id = target, modeInfoIdx = targetIdx, rotation = rotatie, scaling = 1,
            refreshRate = actief ? new() { Numerator = 60000, Denominator = 1000 } : default,
            scanLineOrdering = actief ? SCANLINE_PROGRESSIVE : 0, targetAvailable = beschikbaar ? 1 : 0,
        },
        flags = actief ? DISPLAYCONFIG_PATH_ACTIVE : 0,
    };

    private static DISPLAYCONFIG_MODE_INFO BronMode(uint bron, uint b, uint h, int x, int y)
    {
        var m = new DISPLAYCONFIG_MODE_INFO { infoType = MODE_INFO_TYPE_SOURCE, id = bron, adapterId = LUID.Van(Gpu) };
        m.sourceMode = new() { width = b, height = h, pixelFormat = PIXELFORMAT_32BPP, position = new() { x = x, y = y } };
        return m;
    }

    private static DISPLAYCONFIG_MODE_INFO TargetMode(uint target, uint b, uint h, uint hz)
    {
        var m = new DISPLAYCONFIG_MODE_INFO { infoType = MODE_INFO_TYPE_TARGET, id = target, adapterId = LUID.Van(Gpu) };
        m.targetMode.targetVideoSignalInfo.activeSize = new() { cx = b, cy = h };
        m.targetMode.targetVideoSignalInfo.vSyncFreq = new() { Numerator = hz * 1000, Denominator = 1000 };
        return m;
    }

    /// <summary>
    /// Nagebootste QDC_ALL_PATHS: GPU met bronnen 0 en 1, targets 10 (A, aan, links), 11 (B, aan, rechts, hoofd) en 12 (C, aangesloten maar uit).
    /// </summary>
    private static (CcdIndeling, (string, string)?[]) Opstelling()
    {
        var modes = new[]
        {
            BronMode(0, 1920, 1080, -1920, 0), TargetMode(10, 1920, 1080, 60),
            BronMode(1, 2560, 1440, 0, 0), TargetMode(11, 2560, 1440, 60),
        };
        var paden = new[]
        {
            Pad(0, 10, true, true, 0, 1),
            Pad(1, 11, true, true, 2, 3),
            Pad(0, 11, true, false), Pad(1, 10, true, false),
            Pad(0, 12, true, false), Pad(1, 12, true, false),
            Pad(0, 13, false, false), // niet aangesloten
        };
        var ids = new (string, string)?[] { ("Links", IdA), ("Rechts", IdB), ("Rechts", IdB), ("Links", IdA), ("Derde", IdC), ("Derde", IdC), null };
        return (new CcdIndeling(paden, modes), ids);
    }

    [Fact]
    public void VastleggenLeestActieveEnUitgeschakeldeSchermen()
    {
        var (alle, ids) = Opstelling();
        var s = MonitorProfielen.Vastleggen(alle, ids);
        Assert.Equal(3, s.Count);
        Assert.Equal(new MonitorStand(IdA, "Links", true, 1920, 1080, -1920, 0, 60000, 1000, 0, false), s[0]);
        Assert.Equal(new MonitorStand(IdB, "Rechts", true, 2560, 1440, 0, 0, 60000, 1000, 0, true), s[1]);
        Assert.False(s[2].Aan);
        Assert.Equal(IdC, s[2].MonitorId);
        Assert.Equal(60, s[0].Verversing);
    }

    [Fact]
    public void KoppelenOpIdNietOpVolgorde()
    {
        var profiel = new[]
        {
            new MonitorStand(IdB.ToLowerInvariant(), "B", true, 1, 1, 0, 0, 0, 0, 0, true),
            new MonitorStand("weg", "Weg", true, 1, 1, 0, 0, 0, 0, 0, false),
            new MonitorStand(IdA, "A", true, 1, 1, 0, 0, 0, 0, 0, false),
        };
        var (gekoppeld, ontbrekend) = MonitorProfielen.Koppel(profiel, new[] { IdA, IdB });
        Assert.Equal(new[] { "B", "A" }, gekoppeld.Select(s => s.Naam));
        Assert.Equal("Weg", Assert.Single(ontbrekend).Naam);
    }

    [Fact]
    public void HuidigProfielGeeftZelfdeIndelingTerug()
    {
        var (alle, ids) = Opstelling();
        var p = new MonitorProfiel("nu", DateTime.Now, MonitorProfielen.Vastleggen(alle, ids));
        var doel = MonitorProfielen.Bouw(p, alle, ids);
        Assert.Empty(doel.Overgeslagen);
        Assert.Equal(2, doel.Indeling.Paden.Length);
        Assert.Equal(4, doel.Indeling.Modes.Length);
        foreach (var pad in doel.Indeling.Paden)
        {
            Assert.Equal(DISPLAYCONFIG_PATH_ACTIVE, pad.flags);
            var bron = doel.Indeling.Modes[pad.sourceInfo.modeInfoIdx];
            var target = doel.Indeling.Modes[pad.targetInfo.modeInfoIdx];
            Assert.Equal(MODE_INFO_TYPE_SOURCE, bron.infoType);
            Assert.Equal(pad.sourceInfo.id, bron.id);
            Assert.Equal(MODE_INFO_TYPE_TARGET, target.infoType); // hergebruikt: resolutie en Hz gelijk
            Assert.Equal(pad.targetInfo.id, target.id);
        }
        var links = doel.Indeling.Paden.Single(x => x.targetInfo.id == 10);
        Assert.Equal(-1920, doel.Indeling.Modes[links.sourceInfo.modeInfoIdx].sourceMode.position.x);
    }

    [Fact]
    public void AanzettenHoofdschermEnOntbrekendScherm()
    {
        var (alle, ids) = Opstelling();
        var p = new MonitorProfiel("nieuw", DateTime.Now, new()
        {
            // Volgorde in het profiel wijkt bewust af van de padvolgorde.
            new MonitorStand("\\\\?\\DISPLAY#WEG", "Weg", true, 1920, 1080, 5000, 0, 60, 1, 0, false),
            new MonitorStand(IdC, "Derde", true, 1080, 1920, 3000, 0, 75, 1, 90, true),
            new MonitorStand(IdA, "Links", true, 1920, 1080, 1080, 0, 60000, 1000, 0, false),
            new MonitorStand(IdB, "Rechts", false, 0, 0, 0, 0, 0, 0, 0, false),
        });
        var doel = MonitorProfielen.Bouw(p, alle, ids);
        Assert.Equal("Weg: niet aangesloten", Assert.Single(doel.Overgeslagen));
        Assert.Equal(2, doel.Indeling.Paden.Length);

        var a = doel.Indeling.Paden.Single(x => x.targetInfo.id == 10);
        Assert.Equal(0u, a.sourceInfo.id); // houdt zijn bron
        var bronA = doel.Indeling.Modes[a.sourceInfo.modeInfoIdx].sourceMode;
        Assert.Equal((-1920, 0), (bronA.position.x, bronA.position.y)); // verschoven: C is hoofdscherm

        var c = doel.Indeling.Paden.Single(x => x.targetInfo.id == 12);
        Assert.Equal(1u, c.sourceInfo.id); // vrije bron
        Assert.Equal(ROTATIE_90, c.targetInfo.rotation);
        var bronC = doel.Indeling.Modes[c.sourceInfo.modeInfoIdx].sourceMode;
        Assert.Equal((0, 0, 1080u, 1920u), (bronC.position.x, bronC.position.y, bronC.width, bronC.height));
        Assert.Equal(DISPLAYCONFIG_PATH_MODE_IDX_INVALID, c.targetInfo.modeInfoIdx); // Windows kiest targetmode
        Assert.Equal((75u, 1u), (c.targetInfo.refreshRate.Numerator, c.targetInfo.refreshRate.Denominator));
        Assert.Equal(SCANLINE_PROGRESSIVE, c.targetInfo.scanLineOrdering);
    }

    [Fact]
    public void AndereResolutieLaatTargetmodeAanWindows()
    {
        var (alle, ids) = Opstelling();
        var standen = MonitorProfielen.Vastleggen(alle, ids);
        standen[1] = standen[1] with { Breedte = 1920, Hoogte = 1080 };
        var doel = MonitorProfielen.Bouw(new MonitorProfiel("x", DateTime.Now, standen), alle, ids);
        var b = doel.Indeling.Paden.Single(x => x.targetInfo.id == 11);
        Assert.Equal(DISPLAYCONFIG_PATH_MODE_IDX_INVALID, b.targetInfo.modeInfoIdx);
        Assert.Equal(1920u, doel.Indeling.Modes[b.sourceInfo.modeInfoIdx].sourceMode.width);
        Assert.Equal(3, doel.Indeling.Modes.Length);
    }

    [Fact]
    public void GeenEnkelSchermAanwezigGeeftFout()
    {
        var (alle, ids) = Opstelling();
        var p = new MonitorProfiel("leeg", DateTime.Now, new() { new MonitorStand("niets", "Niets", true, 1, 1, 0, 0, 0, 0, 0, true) });
        var fout = Assert.ThrowsAny<InvalidOperationException>(() => MonitorProfielen.Bouw(p, alle, ids));
        Assert.Equal("fout.geenSchermAangesloten", Assert.IsType<MeldingFout>(fout).Sleutel);
    }

    [Fact]
    public void ProfielJsonHeenEnTerug()
    {
        var (alle, ids) = Opstelling();
        var p = new MonitorProfiel("Thuis", new DateTime(2026, 12, 13, 10, 0, 0), MonitorProfielen.Vastleggen(alle, ids));
        var terug = MonitorProfielen.UitJson(MonitorProfielen.NaarJson(p))!;
        Assert.Equal(p.Naam, terug.Naam);
        Assert.Equal(p.Opgeslagen, terug.Opgeslagen);
        Assert.Equal(p.Schermen, terug.Schermen);
        Assert.DoesNotContain("Verversing\"", MonitorProfielen.NaarJson(p));
    }

    [Theory]
    [InlineData(0, ROTATIE_0)] [InlineData(90, ROTATIE_90)] [InlineData(180, ROTATIE_180)] [InlineData(270, ROTATIE_270)] [InlineData(-90, ROTATIE_270)]
    public void Rotatie(int graden, uint ccd)
    {
        Assert.Equal(ccd, MonitorProfielen.CcdRotatie(graden));
        Assert.Equal(((graden % 360) + 360) % 360, MonitorProfielen.Graden(ccd));
    }
}
