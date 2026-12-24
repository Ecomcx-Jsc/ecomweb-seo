using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace EcomcxSeo.Tests;

/// <summary>Các việc đọc mà trợ lý AI của CMS dùng (GET /ai/*): số liệu đúng, quyền đúng, không ghi gì.</summary>
public partial class PluginApiTests
{
    private const string AiSchema = """
        create table posts (id bigint primary key, title text not null, slug text not null, type text not null, author_id bigint,
            status text not null, locale text not null default 'vi', excerpt text, content jsonb not null default '{}', content_text text,
            password text, meta jsonb not null default '{}', updated_at timestamptz not null default now(),
            published_at timestamptz, created_at timestamptz not null default now());
        """;

    private static async Task<PluginHost> AiHostAsync()
    {
        var host = await PluginHost.StartAsync();
        await host.SqlAsync(AiSchema);
        await host.Options.SetAsync("site_title", "Shop");
        await host.SqlAsync("""
            insert into posts (id, title, slug, type, author_id, status, locale, content_text, meta) values
              (1, 'Chọn giày chạy bộ', 'chon-giay-chay-bo', 'post', 1, 'publish', 'vi', 'Bài về giày chạy bộ. Xem thêm cách chọn tất chạy cho đúng.',
                 '{"_ecx_seo":{"title":"Cách chọn giày chạy bộ cho người mới bắt đầu","description":"Mô tả chung","focusKeywords":["giày chạy bộ"],"score":82}}'),
              (2, 'Giày chạy bộ nữ', 'giay-nu', 'post', 2, 'publish', 'vi', 'Giày cho nữ.',
                 '{"_ecx_seo":{"description":"Mô tả chung","focusKeywords":["Giày chạy bộ"],"score":30}}'),
              (3, 'Cách chọn tất chạy', 'tat-chay', 'post', 2, 'publish', 'vi', 'Tất chạy.', '{}'),
              (4, 'Running shoes', 'running-shoes', 'post', 2, 'publish', 'en', 'Shoes.', '{"_ecx_seo":{"focusKeywords":["giày chạy bộ"]}}'),
              (5, 'Bản nháp', 'nhap', 'post', 1, 'draft', 'vi', '', '{}'),
              (6, 'Giới thiệu', 'gioi-thieu', 'page', 2, 'publish', 'vi', '', '{"_ecx_seo":{"robots":{"noindex":true}}}');
            """);
        return host;
    }

    private static long[] ItemIds(JsonObject result) => result["items"]!.AsArray().Select(i => i!["id"]!.GetValue<long>()).Order().ToArray();

    [PostgresFact]
    public async Task AiOverviewAndIssueListsCountEveryMatchingPost()
    {
        await using var host = await AiHostAsync();
        using var editor = host.Client("editor");
        var overview = (await editor.GetFromJsonAsync<JsonObject>("/ai/overview"))!;
        Assert.Equal(5, overview["totalPosts"]!.GetValue<int>());
        var counts = overview["counts"]!;
        Assert.Equal(3, counts["no_description"]!.GetValue<int>());
        Assert.Equal(4, counts["no_title"]!.GetValue<int>());
        Assert.Equal(2, counts["no_keyword"]!.GetValue<int>());
        Assert.Equal(1, counts["low_score"]!.GetValue<int>());
        Assert.Equal(2, counts["duplicate_description"]!.GetValue<int>());
        Assert.Equal(2, counts["duplicate_keyword"]!.GetValue<int>()); // bài tiếng Anh cùng từ khoá không tính
        Assert.Equal(1, counts["noindex"]!.GetValue<int>());

        var missing = (await editor.GetFromJsonAsync<JsonObject>("/ai/issues?issue=no_description"))!;
        Assert.Equal(3, missing["total"]!.GetValue<int>());
        Assert.Equal(new long[] { 3, 4, 6 }, ItemIds(missing));
        var english = (await editor.GetFromJsonAsync<JsonObject>("/ai/issues?issue=no_description&locale=en"))!;
        Assert.Equal(new long[] { 4 }, ItemIds(english));
        var pages = (await editor.GetFromJsonAsync<JsonObject>("/ai/issues?issue=no_description&type=page"))!;
        Assert.Equal(new long[] { 6 }, ItemIds(pages));
        var drafts = (await editor.GetFromJsonAsync<JsonObject>("/ai/issues?issue=no_description&status=draft"))!;
        Assert.Equal(new long[] { 5 }, ItemIds(drafts));
        using var bad = await editor.GetAsync("/ai/issues?issue=nope");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
    }

    [PostgresFact]
    public async Task AiIssuePagingKeepsTheTrueTotal()
    {
        await using var host = await AiHostAsync();
        await host.SqlAsync("insert into posts (id, title, slug, type, author_id, status) select id, 'P' || id, 'p' || id, 'post', 2, 'publish' from generate_series(100, 169) id");
        using var editor = host.Client("editor");
        var first = (await editor.GetFromJsonAsync<JsonObject>("/ai/issues?issue=no_keyword"))!;
        Assert.Equal(72, first["total"]!.GetValue<int>());
        Assert.Equal(30, first["items"]!.AsArray().Count);
        Assert.Equal(3, first["totalPages"]!.GetValue<int>());
        var last = (await editor.GetFromJsonAsync<JsonObject>("/ai/issues?issue=no_keyword&page=3"))!;
        Assert.Equal(12, last["items"]!.AsArray().Count);
    }

    [PostgresFact]
    public async Task AiReadsFollowTheSamePermissionsAsTheBulkPage()
    {
        await using var host = await AiHostAsync();
        using var author = host.Client("author"); // chỉ edit_posts, id 1
        var mine = (await author.GetFromJsonAsync<JsonObject>("/ai/issues?issue=all&status=all"))!;
        Assert.Equal(new long[] { 1, 5 }, ItemIds(mine));
        using var otherPost = await author.GetAsync("/ai/post?id=2");
        Assert.Equal(HttpStatusCode.NotFound, otherPost.StatusCode);
        using var monitor = host.Client("monitor");
        foreach (var path in new[] { "/ai/overview", "/ai/issues", "/ai/post?id=1", "/ai/conflicts", "/ai/links?id=1", "/ai/redirects" })
        {
            using var denied = await monitor.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using var found = await monitor.GetAsync("/ai/not-found");
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        using var authorNotFound = await author.GetAsync("/ai/not-found");
        Assert.Equal(HttpStatusCode.Forbidden, authorNotFound.StatusCode);
    }

    [PostgresFact]
    public async Task AiPostDetailExplainsTheScoreAndWhatGoogleIsGiven()
    {
        await using var host = await AiHostAsync();
        using var editor = host.Client("editor");
        var byId = (await editor.GetFromJsonAsync<JsonObject>("/ai/post?id=2"))!;
        Assert.Equal("Giày chạy bộ nữ - Shop", byId["shown"]!["title"]!.GetValue<string>());
        Assert.Equal("Mô tả chung", byId["shown"]!["description"]!.GetValue<string>());
        Assert.Equal(30, byId["storedScore"]!.GetValue<int>());
        var failed = byId["failed"]!.AsArray().Select(c => c!["id"]!.GetValue<string>()).ToList();
        Assert.Contains("length", failed);
        Assert.All(byId["failed"]!.AsArray(), c => Assert.NotEmpty(c!["why"]!.GetValue<string>()));
        var byTitle = (await editor.GetFromJsonAsync<JsonObject>("/ai/post?q=" + Uri.EscapeDataString("tất chạy")))!;
        Assert.Equal(3, byTitle["id"]!.GetValue<long>());
        var several = (await editor.GetFromJsonAsync<JsonObject>("/ai/post?q=" + Uri.EscapeDataString("giày chạy")))!;
        Assert.Null(several["id"]);
        Assert.Equal(2, several["matches"]!.AsArray().Count);
    }

    [PostgresFact]
    public async Task AiConflictsGroupPostsFightingForTheSameKeywordPerLocale()
    {
        await using var host = await AiHostAsync();
        using var editor = host.Client("editor");
        var result = (await editor.GetFromJsonAsync<JsonObject>("/ai/conflicts?kind=keyword"))!;
        Assert.Equal(1, result["total"]!.GetValue<int>());
        var group = result["items"]![0]!;
        Assert.Equal("giày chạy bộ", group["value"]!.GetValue<string>());
        Assert.Equal(new long[] { 1, 2 }, group["posts"]!.AsArray().Select(p => p!["id"]!.GetValue<long>()).Order().ToArray());
    }

    [PostgresFact]
    public async Task AiLinkSuggestionsComeFromTextThatIsReallyThere()
    {
        await using var host = await AiHostAsync();
        using var editor = host.Client("editor");
        var result = (await editor.GetFromJsonAsync<JsonObject>("/ai/links?id=1"))!;
        var only = Assert.Single(result["items"]!.AsArray());
        Assert.Equal(3, only!["id"]!.GetValue<long>());
        Assert.Equal("cách chọn tất chạy", only["anchor"]!.GetValue<string>());
        Assert.Equal("/tat-chay", only["path"]!.GetValue<string>());

        // Đã liên kết rồi thì không gợi ý lại
        await host.SqlAsync("""
            update posts set content = '{"blocks":[{"type":"html","data":{"html":"<p><a href=\"/tat-chay\">tất</a></p>"}}]}' where id = 1
            """);
        Assert.Empty((await editor.GetFromJsonAsync<JsonObject>("/ai/links?id=1"))!["items"]!.AsArray());
    }

    [PostgresFact]
    public async Task AiNotFoundAndRedirectReadsNeverWrite()
    {
        await using var host = await AiHostAsync();
        await host.SqlAsync("""
            insert into ecx_seo_404 (uri, hits) values ('/giay-cu', 40), ('/wp-login.php', 99), ('/it', 1);
            insert into ecx_seo_redirects (sources, target, type) values
              ('[{"pattern":"/a","comparison":"exact","ignoreCase":true}]', '/b', 301),
              ('[{"pattern":"/b","comparison":"exact","ignoreCase":true}]', '/c', 301),
              ('[{"pattern":"/x","comparison":"exact","ignoreCase":true}]', '/y', 301),
              ('[{"pattern":"/y","comparison":"exact","ignoreCase":true}]', '/x', 301);
            """);
        Monitor404.DiscardPending();
        Monitor404.Record("/pending", null, null, null, false, () => Task.CompletedTask);
        using var editor = host.Client("editor");
        var notFound = (await editor.GetFromJsonAsync<JsonObject>("/ai/not-found"))!;
        Assert.Equal(3, notFound["total"]!.GetValue<int>());
        Assert.Equal("/wp-login.php", notFound["items"]![0]!["uri"]!.GetValue<string>());
        Assert.True(notFound["items"]![0]!["probe"]!.GetValue<bool>());
        Assert.False(notFound["items"]![1]!["probe"]!.GetValue<bool>());

        var redirects = (await editor.GetFromJsonAsync<JsonObject>("/ai/redirects"))!;
        Assert.Equal(4, redirects["total"]!.GetValue<int>());
        var problems = redirects["problems"]!.AsArray();
        Assert.Equal(2, problems.Count(p => p!["problem"]!.GetValue<string>() == "loop"));
        Assert.Single(problems, p => p!["problem"]!.GetValue<string>() == "chain");
        var found = (await editor.GetFromJsonAsync<JsonObject>("/ai/redirects?search=/x"))!;
        Assert.Equal(2, found["total"]!.GetValue<int>());
        Monitor404.DiscardPending();
    }

    [PostgresFact]
    public async Task NotFoundHitsSurviveAWriteThatFails()
    {
        await using var host = await AiHostAsync();
        Monitor404.DiscardPending();
        Monitor404.Record("/kept", null, null, null, false, () => Task.CompletedTask);
        await host.SqlAsync("alter table ecx_seo_404 rename to away");
        await Assert.ThrowsAnyAsync<Exception>(() => Monitor404.FlushAsync(host.Db, host.Options, CancellationToken.None));
        await host.SqlAsync("alter table away rename to ecx_seo_404");
        Monitor404.Record("/kept", null, null, null, false, () => Task.CompletedTask);
        await Monitor404.FlushAsync(host.Db, host.Options, CancellationToken.None);
        using var editor = host.Client("editor");
        var list = (await editor.GetFromJsonAsync<JsonObject>("/ai/not-found"))!;
        Assert.Equal(2, list["items"]![0]!["hits"]!.GetValue<long>());
    }
}
