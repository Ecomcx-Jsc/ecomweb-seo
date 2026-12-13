using System.Net;
using Cms.Plugin.Sdk.Services;

namespace EcomcxSeo.Tests;

public class AnalysisTests
{
    [Theory]
    [InlineData("https://shop.example:444/details")]
    [InlineData("http://shop.example/details")]
    [InlineData("https://another.example/details")]
    public async Task FailsWhenTheRedirectChainEndsOutsideTheOrigin(string location)
    {
        var site = new Uri("https://shop.example");
        var http = new FakeHttp(request => new(HttpStatusCode.OK) { RequestMessage = new(HttpMethod.Get, location) });

        var page = await Analysis.FetchAsync(http, site, site, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Contains("analysis.redirect_outside_site", page.Error);
    }

    [Fact]
    public async Task ReadsBodyAndSendsUserAgent()
    {
        var site = new Uri("https://shop.example");
        HttpRequestMessage? seen = null;
        var http = new FakeHttp(request =>
        {
            seen = request;
            return new(HttpStatusCode.OK) { Content = new StringContent("<html>hi</html>"), RequestMessage = request };
        });

        var page = await Analysis.FetchAsync(http, site, site, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Null(page.Error);
        Assert.Equal("<html>hi</html>", page.Html);
        Assert.Contains("EcomcxSEO", seen!.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task PermissionErrorBecomesAPageError()
    {
        var url = new Uri("https://rival.example");
        var http = new FakeHttp(_ => throw new PluginPermissionException("no network permission"));

        var page = await Analysis.FetchAsync(http, url, null, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.NotNull(page.Error);
        Assert.Null(page.Html);
    }

    [Fact]
    public async Task DeadlineIncludesReadingTheResponseBody()
    {
        var site = new Uri("https://shop.example");
        var http = new FakeHttp(request => new(HttpStatusCode.OK) { Content = new StreamContent(new SlowBody()), RequestMessage = request });
        var page = await Analysis.FetchAsync(http, site, site, TimeSpan.FromMilliseconds(50), CancellationToken.None);

        Assert.Contains("analysis.timed_out", page.Error);
        Assert.Null(page.Html);
    }

    private sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> handler) : IPluginHttp
    {
        public IReadOnlyList<string> AllowedHosts => [];
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct = default) => Task.FromResult(handler(request));
        public Task<T?> GetJsonAsync<T>(string url, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<HttpResponseMessage> PostJsonAsync<T>(string url, T body, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class SlowBody : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }
}
