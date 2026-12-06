using System.Net;

namespace EcomcxSeo.Tests;

public class AnalysisTests
{
    [Theory]
    [InlineData("https://shop.example:444/details")]
    [InlineData("http://shop.example/details")]
    [InlineData("https://another.example/details")]
    public async Task StopsAtTheFirstRedirectOutsideTheOrigin(string location)
    {
        var site = new Uri("https://shop.example");
        var requests = new List<string>();
        using var client = new HttpClient(new Handler(request =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            return new(HttpStatusCode.Redirect)
            {
                Headers = { Location = requests.Count == 1 ? new Uri("/next", UriKind.Relative) : new Uri(location) },
            };
        }));

        var page = await Analysis.FetchAsync(client, site, site, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Contains("analysis.redirect_outside_site", page.Error);
        Assert.Equal(new[] { "/", "/next" }, requests);
    }

    [Fact]
    public async Task DeadlineIncludesReadingTheResponseBody()
    {
        var site = new Uri("https://shop.example");
        using var client = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new SlowBody()) }));
        var page = await Analysis.FetchAsync(client, site, site, TimeSpan.FromMilliseconds(50), CancellationToken.None);

        Assert.Contains("analysis.timed_out", page.Error);
        Assert.Null(page.Html);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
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
