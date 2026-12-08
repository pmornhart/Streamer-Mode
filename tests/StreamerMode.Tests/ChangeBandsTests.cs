using StreamerMode.Core.Obs;
using StreamerMode.Core.Detection;
using Xunit;

namespace StreamerMode.Tests;

public class ChangeBandsTests
{
    [Fact]
    public void FirstFrameReadsEverything()
    {
        var b = new ChangeBands(10);
        Assert.Equal(new[] { (0, 100) }, b.Update(new long[10], 100));
    }

    [Fact]
    public void OnlyChangedBandPlusNeighboursIsRead()
    {
        var b = new ChangeBands(10);
        var h = new long[20];
        b.Update(h, 200);
        h = (long[])h.Clone();
        h[5] = 42;
        Assert.Equal(new[] { (40, 30) }, b.Update(h, 200));
        Assert.Empty(b.Update(h, 200));
    }

    [Fact]
    public void LargeChangeReadsAll()
    {
        var b = new ChangeBands(10);
        var h = new long[10];
        b.Update(h, 100);
        var h2 = Enumerable.Range(1, 10).Select(i => (long)i).ToArray();
        Assert.Equal(new[] { (0, 100) }, b.Update(h2, 100));
    }

    [Fact]
    public void LastBandIsClippedToImage()
    {
        var b = new ChangeBands(10);
        var h = new long[10];
        b.Update(h, 95);
        h = (long[])h.Clone();
        h[9] = 1;
        Assert.Equal(new[] { (80, 15) }, b.Update(h, 95));
    }

    [Fact]
    public void MergeReplacesLinesInRescannedArea()
    {
        OcrLine L(string t, double y) => new(new[] { new OcrWord(t, new PixelRect(0, y, 50, 10)) });
        var cached = new List<OcrLine> { L("oben", 5), L("alt", 45), L("unten", 95) };
        var merged = ChangeBands.Merge(cached, new() { (40, 20) }, new() { L("neu", 46) });
        Assert.Equal(new[] { "oben", "unten", "neu" }, merged.Select(l => l.Words[0].Text));
    }
}

public class ObsLayoutTests
{
    private static ObsMaskLayout Layout(string json) =>
        ObsMaskLayout.FromTransform(System.Text.Json.Nodes.JsonNode.Parse(json)!);

    [Fact]
    public void FullScreenCaptureIsIdentity()
    {
        var l = Layout("""{"positionX":0,"positionY":0,"scaleX":1,"scaleY":1,"alignment":5,"boundsType":"OBS_BOUNDS_NONE","sourceWidth":1920,"sourceHeight":1080}""");
        Assert.Equal(new PixelRect(100, 50, 200, 20), l.Map(new PixelRect(100, 50, 200, 20)));
    }

    [Fact]
    public void ScaledAndMovedCapture()
    {
        // 4K-Monitor halb so groß, 100 px nach rechts verschoben
        var l = Layout("""{"positionX":100,"positionY":0,"scaleX":0.5,"scaleY":0.5,"alignment":5,"boundsType":"OBS_BOUNDS_NONE","sourceWidth":3840,"sourceHeight":2160}""");
        Assert.Equal(new PixelRect(150, 25, 100, 10), l.Map(new PixelRect(100, 50, 200, 20)));
    }

    [Fact]
    public void CropCutsAway()
    {
        var l = Layout("""{"positionX":0,"positionY":0,"scaleX":1,"scaleY":1,"alignment":5,"boundsType":"OBS_BOUNDS_NONE","sourceWidth":1920,"sourceHeight":1080,"cropLeft":500}""");
        Assert.Null(l.Map(new PixelRect(100, 50, 200, 20)));
        Assert.Equal(new PixelRect(0, 50, 100, 20), l.Map(new PixelRect(400, 50, 200, 20)));
    }

    [Fact]
    public void BoundsScaleInnerCentered()
    {
        // 1920x1080 in einen 960x960-Rahmen: Faktor 0,5, oben/unten je 210 px Rand
        var l = Layout("""{"positionX":0,"positionY":0,"alignment":5,"boundsType":"OBS_BOUNDS_SCALE_INNER","boundsAlignment":0,"boundsWidth":960,"boundsHeight":960,"sourceWidth":1920,"sourceHeight":1080}""");
        Assert.Equal(new PixelRect(0, 210, 960, 540), l.Map(new PixelRect(0, 0, 1920, 1080)));
    }

    [Fact]
    public void CenterAlignment()
    {
        var l = Layout("""{"positionX":960,"positionY":540,"scaleX":1,"scaleY":1,"alignment":0,"boundsType":"OBS_BOUNDS_NONE","sourceWidth":1920,"sourceHeight":1080}""");
        Assert.Equal(new PixelRect(0, 0, 10, 10), l.Map(new PixelRect(0, 0, 10, 10)));
    }
}

public class WebsiteTests
{
    [Theory]
    [InlineData("paypal.com", "https://www.paypal.com/myaccount/summary", null, true)]
    [InlineData("mail.google.com", "mail.google.com/mail/u/0/#inbox", null, true)]
    [InlineData("mail.google.com", "https://www.google.com/search?q=x", "Google Suche", false)]
    [InlineData("google.com/maps", "https://www.google.com/maps/place/x", null, true)]
    [InlineData("google.com/maps", "https://www.google.com/search", null, false)]
    [InlineData("Online-Banking", null, "Sparkasse | Online-Banking – Google Chrome", true)]
    [InlineData("paypal.com", null, "PayPal: Übersicht – Mozilla Firefox", true)]
    [InlineData("paypal.com", "https://notpaypal.com", null, false)]
    public void Matches(string rule, string? url, string? title, bool expected) =>
        Assert.Equal(expected, WebsiteMatcher.Matches(rule, url, title));
}

public class SettingsTests
{
    [Fact]
    public void OldProcessListIsMigrated()
    {
        var s = new StreamerMode.Core.Settings.StreamerSettings
        {
            Triggers = new(), TriggerProcesses = new() { "Outlook.exe", "KeePass" }, ScanIntervalMs = 600,
        };
        s.Migrate();
        Assert.Equal(new[] { "outlook", "keepass" }, s.Triggers.Select(t => t.Match));
        Assert.Null(s.TriggerProcesses);
        Assert.Equal(50, s.ScanIntervalMs);
    }
}

public class RegionTrackerHoldTests
{
    [Fact]
    public void Grober_Durchgang_entfernt_nichts_genauer_schon()
    {
        var t = new StreamerMode.Core.Detection.RegionTracker(TimeSpan.FromMilliseconds(400));
        var r = new StreamerMode.Core.Detection.PixelRect(10, 10, 100, 20);
        var t0 = DateTime.UtcNow;
        t.Update(new[] { r }, t0);
        Assert.Single(t.Update(Array.Empty<StreamerMode.Core.Detection.PixelRect>(), t0.AddMilliseconds(600), allowRemoval: false));
        Assert.Single(t.Update(Array.Empty<StreamerMode.Core.Detection.PixelRect>(), t0.AddMilliseconds(800)));
        Assert.Empty(t.Update(Array.Empty<StreamerMode.Core.Detection.PixelRect>(), t0.AddMilliseconds(1100)));
    }
}
