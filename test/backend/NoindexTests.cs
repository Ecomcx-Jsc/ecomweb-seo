using System.Text.Json.Nodes;

namespace EcomcxSeo.Tests;

public class NoindexTests
{
    private static JsonObject Settings(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void PostRobotsOverrideTypeAndSiteRobotsButNotANoindexedType()
    {
        var site = Settings("""{"general":{"robots":{"noindex":true}},"titles":{"postTypes":{"page":{"noindex":true}}}}""");
        Assert.True(SeoSettings.PostNoindex(site, "post", null));
        Assert.False(SeoSettings.PostNoindex(site, "post", JsonNode.Parse("""{"robots":{"noindex":false}}""")));
        Assert.True(SeoSettings.PostNoindex(site, "page", JsonNode.Parse("""{"robots":{"noindex":false}}""")));
        var typed = Settings("""{"titles":{"postTypes":{"product":{"robots":{"noindex":true}}}}}""");
        Assert.True(SeoSettings.PostNoindex(typed, "product", JsonNode.Parse("""{"robots":{"nofollow":true}}""")));
    }

    [Fact]
    public void PasswordProtectedPostsAreNoindexUnlessTheSettingIsOff()
    {
        Assert.True(SeoSettings.PostNoindex(Settings("{}"), "post", null, passwordProtected: true));
        Assert.False(SeoSettings.PostNoindex(Settings("""{"general":{"noindexPasswordProtected":false}}"""), "post", null, passwordProtected: true));
    }
}
