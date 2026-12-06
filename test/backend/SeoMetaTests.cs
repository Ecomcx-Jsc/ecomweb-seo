using System.Text.Json.Nodes;

namespace EcomcxSeo.Tests;

public class SeoMetaTests
{
    [Fact]
    public void ExposesDefaultSchemaOverrideWhileKeepingTheFocusKeywordPrivate()
    {
        var meta = JsonNode.Parse("""{"disableDefaultSchema":true,"focusKeywords":["private keyword"]}""");
        var visible = SeoMeta.PublicPart(meta);
        Assert.True(visible["disableDefaultSchema"]!.GetValue<bool>());
        Assert.False(visible.ContainsKey("focusKeywords"));
    }
}
