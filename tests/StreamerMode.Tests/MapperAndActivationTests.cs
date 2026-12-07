using System.Text.Json.Nodes;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Detection;
using StreamerMode.Core.Obs;
using Xunit;

namespace StreamerMode.Tests;

public class MapperTests
{
    private static OcrLine Line(params (string Text, double X)[] words) =>
        new(words.Select(w => new OcrWord(w.Text, new PixelRect(w.X, 100, w.Text.Length * 10, 20))).ToList());

    [Fact]
    public void MapsMatchToWordBounds()
    {
        var mapper = new RedactionMapper(new SensitiveTextDetector());
        var line = Line(("Ruf", 0), ("0151", 50), ("23456789", 100), ("danke", 200));
        var rects = mapper.FindRegions(new[] { line });
        var r = Assert.Single(rects);
        Assert.True(r.X <= 50 && r.Right >= 180, $"{r}");
        Assert.True(r.Right < 200, "„danke“ darf nicht geschwärzt werden");
    }

    [Fact]
    public void PartialWordIsCutProportionally()
    {
        var mapper = new RedactionMapper(new SensitiveTextDetector(new[] { SensitiveCategory.LabeledValue }));
        // „Passwort:geheim12“ als ein einziges OCR-Wort, 17 Zeichen × 10 px
        var line = Line(("Passwort:geheim12", 0));
        var r = Assert.Single(mapper.FindRegions(new[] { line }));
        Assert.InRange(r.X, 80, 90);
        Assert.Equal(170, r.Right, 1);
    }

    [Fact]
    public void LabeledPhoneCoversRestOfLine()
    {
        var mapper = new RedactionMapper(new SensitiveTextDetector());
        var r = Assert.Single(mapper.FindRegions(new[] { Line(("Tel.:", 0), ("0151", 50), ("23456789", 100)) }));
        Assert.True(r.X >= 50 && r.Right >= 180, $"{r}");
    }

    [Fact]
    public void TrackerHoldsAndExpires()
    {
        var t = new RegionTracker(TimeSpan.FromSeconds(2));
        var t0 = DateTime.UtcNow;
        var rect = new PixelRect(10, 10, 100, 20);
        Assert.Single(t.Update(new[] { rect }, t0));
        Assert.Single(t.Update(Array.Empty<PixelRect>(), t0.AddSeconds(1)));
        Assert.Empty(t.Update(Array.Empty<PixelRect>(), t0.AddSeconds(3)));
    }

    [Fact]
    public void TrackerDoesNotDuplicateSlightlyMovedRegion()
    {
        var t = new RegionTracker(TimeSpan.FromSeconds(2));
        var t0 = DateTime.UtcNow;
        t.Update(new[] { new PixelRect(10, 10, 100, 20) }, t0);
        Assert.Single(t.Update(new[] { new PixelRect(11, 10, 100, 20) }, t0.AddMilliseconds(500)));
    }
}

public class ActivationTests
{
    [Fact]
    public void AutomaticFollowsTriggers()
    {
        var c = new ActivationController(ActivationMode.Automatic);
        var events = new List<bool>();
        c.ActiveChanged += (a, _) => events.Add(a);

        c.SetTrigger("process:outlook", "Outlook", true);
        Assert.True(c.IsActive);
        c.SetTrigger("obs:stream", "OBS streamt", true);
        c.SetTrigger("process:outlook", "Outlook", false);
        Assert.True(c.IsActive);
        c.SetTrigger("obs:stream", "OBS streamt", false);
        Assert.False(c.IsActive);
        Assert.Equal(new[] { true, false }, events);
    }

    [Fact]
    public void OffIgnoresTriggersAndOnIgnoresMissingTriggers()
    {
        var c = new ActivationController(ActivationMode.Off);
        c.SetTrigger("process:outlook", "Outlook", true);
        Assert.False(c.IsActive);
        c.Mode = ActivationMode.On;
        c.SetTrigger("process:outlook", "Outlook", false);
        Assert.True(c.IsActive);
    }

    [Fact]
    public void ToggleSwitchesOnAndOff()
    {
        var c = new ActivationController(ActivationMode.Automatic);
        c.Toggle();
        Assert.True(c.IsActive);
        c.Toggle();
        Assert.False(c.IsActive);
        Assert.Equal(ActivationMode.Off, c.Mode);
    }

    [Fact]
    public void ProcessMatching()
    {
        var hits = ProcessTriggerMatcher.Match(
            new[] { "Outlook.EXE", "thunderbird", @"C:\Program Files\obs-studio\bin\64bit\obs64.exe", "  " },
            new[] { "OUTLOOK", "explorer", "obs64" });
        Assert.Equal(new[] { "outlook", "obs64" }, hits);
    }
}

public class ObsTests
{
    [Fact]
    public void AuthMatchesObsWebSocketSpec()
    {
        // Beispielwerte aus der obs-websocket-5-Protokollbeschreibung
        var auth = ObsWebSocketClient.ComputeAuth("supersecretpassword",
            "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=");
        Assert.Equal("1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=", auth);
    }

    [Fact]
    public void TracksStreamAndRecordEvents()
    {
        var c = new ObsWebSocketClient("localhost", 4455, null);
        c.HandleMessage(JsonNode.Parse("""{"op":7,"d":{"requestType":"GetStreamStatus","responseData":{"outputActive":true}}}""")!);
        Assert.True(c.IsStreaming);
        c.HandleMessage(JsonNode.Parse("""{"op":5,"d":{"eventType":"RecordStateChanged","eventData":{"outputActive":true,"outputState":"OBS_WEBSOCKET_OUTPUT_STARTED"}}}""")!);
        Assert.True(c.IsRecording);
        c.HandleMessage(JsonNode.Parse("""{"op":5,"d":{"eventType":"StreamStateChanged","eventData":{"outputActive":false}}}""")!);
        Assert.False(c.IsStreaming);
        Assert.True(c.IsRecording);
    }
}

public class StreamingAppsTests
{
    [Fact]
    public void Meld_Studio_wird_erkannt()
    {
        var running = new HashSet<string> { "explorer", "meldstudio" };
        var hits = StreamerMode.Core.Activation.StreamingApps.Running(new[] { "meld", "streamlabs" }, running);
        Assert.Single(hits);
        Assert.Equal("Meld Studio", hits[0].Name);
    }

    [Fact]
    public void Ausgeschaltete_Programme_zaehlen_nicht()
    {
        var running = new HashSet<string> { "meldstudio", "streamlabs obs" };
        var hits = StreamerMode.Core.Activation.StreamingApps.Running(new[] { "streamlabs" }, running);
        Assert.Equal("streamlabs", Assert.Single(hits).Id);
    }

    [Fact]
    public void Standard_enthaelt_Meld()
    {
        Assert.Contains("meld", new StreamerMode.Core.Settings.StreamerSettings().StreamingAppsWhenRunning);
    }
}

public class FindingCounterTests
{
    [Fact]
    public void Zaehlt_nur_neue_Fundstellen()
    {
        var c = new FindingCounter();
        var mail = (new PixelRect(10, 10, 100, 20), SensitiveCategory.Email);
        Assert.Single(c.NewOnes("m", new[] { mail }));
        Assert.Empty(c.NewOnes("m", new[] { mail }));
        var phone = (new PixelRect(10, 50, 80, 20), SensitiveCategory.Phone);
        Assert.Equal(SensitiveCategory.Phone, Assert.Single(c.NewOnes("m", new[] { mail, phone })));
        Assert.Single(c.NewOnes("anderer", new[] { mail }));
    }
}
