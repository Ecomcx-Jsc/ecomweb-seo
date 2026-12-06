using Cms.Plugin.Sdk.Contracts;

namespace EcomcxSeo.Tests;

public class RedirectsTests
{
    private static readonly Uri Site = new("https://shop.example");

    [Theory]
    [InlineData("exact", "/A", "/a")]
    [InlineData("exact", "/a", "https://shop.example/a/?campaign=one#anchor")]
    [InlineData("exact", "/a", "/folder/../a")]
    [InlineData("start", "/news", "/news/new")]
    [InlineData("contains", "/sale", "/new/sale")]
    [InlineData("end", "/old", "/new/old")]
    [InlineData("regex", "^/news/(.*)$", "/news/$1")]
    [InlineData("regex", @"^/news/(\d+)$", "/news/$1")]
    [InlineData("regex", "^/(news)$", "/$1")]
    public void RejectsSelfRedirects(string comparison, string from, string to)
    {
        Assert.NotNull(Redirects.Validate(new([new(from, comparison)], to), [], Site));
    }

    [Fact]
    public void RejectsCycleAcrossRulesAndStopsPreviouslyStoredCycle()
    {
        var first = Rule(19, "/a", "/b");
        var input = new RedirectInput([new("/b")], "/a");
        Assert.NotNull(Redirects.Validate(input, [first], Site));
        var reverse = Redirects.ToRule(20, input);
        Assert.Null(RedirectMatching.Resolve([first, reverse], "/a?source=test", Site));
        Assert.Null(RedirectMatching.Resolve([first, reverse], "/b", Site));
    }

    [Fact]
    public void AllowsExternalPathsAndLegitimateRegexSubstitutions()
    {
        Assert.Null(Redirects.Validate(new([new("/a")], "https://elsewhere.example/a"), [], Site));
        Assert.Null(Redirects.Validate(new([new("/A", IgnoreCase: false)], "/a"), [], Site));
        var rule = Redirects.ToRule(1, new([new("^/old/(.+)$", "regex")], "/new/$1"));
        Assert.Equal("/new/guide", RedirectMatching.Resolve([rule], "/old/guide", Site)?.Target);
    }

    [Theory]
    [InlineData("javascript:example")]
    [InlineData("mailto:info@example.com")]
    [InlineData("ftp://example.com")]
    [InlineData("//example.com/path")]
    [InlineData("/\\example.com/path")]
    [InlineData("https:/broken")]
    [InlineData("https://user@example.com")]
    [InlineData("/new\r\npath")]
    public void RejectsInvalidTargetsAtWriteAndResolve(string target)
    {
        var input = new RedirectInput([new("/old")], target);
        Assert.NotNull(Redirects.Validate(input, [], Site));
        Assert.Null(RedirectMatching.Resolve([Redirects.ToRule(1, input)], "/old", Site));
    }

    [Fact]
    public void ChecksTargetAfterRegexExpansion()
    {
        var rule = Redirects.ToRule(1, new([new("^/old(.*)$", "regex")], "/$1"));
        Assert.Null(RedirectMatching.Resolve([rule], "/old/example", Site));
    }

    [Theory]
    [InlineData("/new#details", "/new?x=new%20value&utm=search#details")]
    [InlineData("/new?x=kept#details", "/new?x=kept&utm=search#details")]
    [InlineData("https://elsewhere.example/new?%78=kept#details", "https://elsewhere.example/new?%78=kept&utm=search#details")]
    public void MergesQueryBeforeFragmentAndKeepsDestinationValue(string target, string expected)
    {
        Assert.Equal(expected, RedirectMatching.KeepQuery(target, [new("x", "new value"), new("utm", "search")]));
    }

    [Theory]
    [InlineData(301, 308)]
    [InlineData(302, 307)]
    [InlineData(307, 307)]
    [InlineData(308, 308)]
    [InlineData(410, 404)]
    [InlineData(451, 404)]
    public void ReportsHttpStatusSupportedByRuntime(int configured, int legacy)
    {
        Assert.Equal(legacy, Redirects.EffectiveStatus(configured, exact: false));
        Assert.Equal(configured, Redirects.EffectiveStatus(configured, exact: true));
    }

    [Theory]
    [InlineData(410)]
    [InlineData(451)]
    public void TerminalRulesUseTheFeatureExposedByTheLoadedSdk(int status)
    {
        var request = new ResolveRequest { Path = "/old" };
        Redirects.SetTerminalStatus(request, status);
        var feature = typeof(ResolveRequest).GetProperty("GoneStatusCode");
        if (Environment.GetEnvironmentVariable("SEO_TEST_EXACT_HTTP") == "1") Assert.NotNull(feature);
        if (feature is null)
        {
            Assert.Equal(Redirects.GonePath, request.Path);
            Assert.Equal(404, Redirects.StatusCodes()[status]);
        }
        else
        {
            Assert.Equal("/old", request.Path);
            Assert.Equal(status, feature.GetValue(request));
            Assert.Equal(status, Redirects.StatusCodes()[status]);
        }
        Assert.Null(request.Redirect);
    }

    [Fact]
    public void Preserves404RowsThatCannotBecomeSources()
    {
        var chosen = Monitor404.ValidSources([(1, "/target?q=one"), (2, "/missing"), (3, "/cycle"), (4, "//elsewhere.example")],
            new([], "/target"), [Rule(5, "/target", "/cycle")], Site);
        Assert.Equal(new[] { (2L, new RedirectSource("/missing")) }, chosen);
    }

    private static RedirectRule Rule(long id, string from, string to) => Redirects.ToRule(id, new([new(from)], to));
}
