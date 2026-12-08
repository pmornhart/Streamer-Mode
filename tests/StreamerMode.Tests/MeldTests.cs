using StreamerMode.Core.Detection;
using StreamerMode.Core.Meld;
using StreamerMode.Core.Stream;

namespace StreamerMode.Tests;

public class MeldTests
{
    private const string Init = """
    {"type":10,"id":0,"data":{"meld":{
      "methods":[["showScene",5],["setProperty",9],["toggleLayer",6]],
      "signals":[["sessionChanged",1]],
      "properties":[[1,"isStreaming",[0,2],false],[2,"isRecording",[0,3],true],
        [3,"session",[0,1],{"items":{
          "AAAA":{"type":"scene","index":0,"name":"Live","current":true,"staged":false},
          "BBBB":{"type":"layer","parent":"AAAA","index":0,"name":"Masken","visible":false,"url":"http://localhost:47920/","x":0,"y":0,"width":1920,"height":1080},
          "CCCC":{"type":"layer","parent":"AAAA","index":1,"name":"Kamera","visible":true}
        }}]]}}}
    """;

    [Fact]
    public void Liest_Startwerte_und_Ebenen()
    {
        var c = new MeldClient();
        Assert.True(c.Handle(Init));
        Assert.False(c.IsStreaming);
        Assert.True(c.IsRecording);
        Assert.True(c.CanSetProperty);
        Assert.Equal("AAAA", MeldSession.CurrentSceneId(c.Session));
        var layer = Assert.Single(MeldSession.MaskLayers(c.Session, 47920));
        Assert.Equal("BBBB", layer.Id);
        Assert.False(layer.Visible);
    }

    [Fact]
    public void Uebernimmt_Aenderungen()
    {
        var c = new MeldClient();
        c.Handle(Init);
        Assert.True(c.Handle("""{"type":2,"data":[{"object":"meld","signals":{"2":[]},"properties":{"1":true}}]}"""));
        Assert.True(c.IsStreaming);
    }

    [Fact]
    public void Masken_in_Prozent()
    {
        var json = MaskPage.ToJson(new[] { new PixelRect(192, 108, 960, 54) }, 1920, 1080, "#E5383B");
        Assert.Equal("{\"c\":\"#E5383B\",\"r\":[[10,10,50,5]]}", json);
        Assert.Contains("#000000", MaskPage.ToJson(Array.Empty<PixelRect>(), 1920, 1080, "rot\"<script>"));
    }
}

public class MaskPageHtmlTests
{
    [Fact]
    public void Startwerte_sind_eingebaut()
    {
        var html = MaskPage.HtmlWith("{\"c\":\"#000000\",\"r\":[[1,2,3,4]]}");
        Assert.Contains("window.__start = {\"c\":\"#000000\",\"r\":[[1,2,3,4]]};", html);
        Assert.Contains("draw(window.__start)", html);
    }
}
