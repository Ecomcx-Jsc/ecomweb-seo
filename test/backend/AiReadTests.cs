using System.Text.Json.Nodes;
using Cms.Plugin.Sdk.Ai;
using Microsoft.Extensions.DependencyInjection;

namespace EcomcxSeo.Tests;

/// <summary>Các việc đọc của trợ lý AI (IAiAction): số liệu đúng, quyền đúng, không ghi gì.</summary>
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

    private static IAiAction Action(IServiceScope scope, string name) =>
        scope.ServiceProvider.GetServices<IAiAction>().Single(a => a.Id == "ecomcx-seo." + name);

    private static Person As(string role) => new(role == "author" ? 1 : 2, RoleCaps(role));

    /// <summary>Gọi việc như CMS gọi, rồi kiểm mọi trường trả ra đều khai trong OutputSchema (trường không khai bị core bỏ).</summary>
    private static async Task<JsonObject> Read(PluginHost host, string role, string name, string input = "{}")
    {
        using var scope = host.Services.CreateScope();
        var action = Action(scope, name);
        Assert.Equal(AiRisk.Read, action.Risk);
        var data = (JsonObject)(await Run(action, As(role), input)).Data!;
        Declared(data, action.OutputSchema, name);
        return data;
    }

    private static void Declared(JsonNode? data, JsonObject schema, string path)
    {
        switch (data)
        {
            case JsonObject o:
                var properties = schema["properties"] as JsonObject;
                foreach (var (key, value) in o)
                {
                    Assert.True(properties?[key] is JsonObject, $"{path}.{key} is not in the output schema");
                    Declared(value, (JsonObject)properties![key]!, $"{path}.{key}");
                }
                break;
            case JsonArray a when a.Count > 0:
                Assert.True(schema["items"] is JsonObject, $"{path}[] has no item schema");
                foreach (var item in a) Declared(item, (JsonObject)schema["items"]!, path + "[]");
                break;
        }
    }

    private static string Problem(JsonObject data) => data["problem"]!.GetValue<string>();

    private static long[] ItemIds(JsonObject result) => result["items"]!.AsArray().Select(i => i!["id"]!.GetValue<long>()).Order().ToArray();

    [PostgresFact]
    public async Task AiOverviewAndIssueListsCountEveryMatchingPost()
    {
        await using var host = await AiHostAsync();
        var overview = await Read(host, "editor", "overview");
        Assert.Equal(5, overview["totalPosts"]!.GetValue<int>());
        var counts = overview["counts"]!;
        Assert.Equal(3, counts["no_description"]!.GetValue<int>());
        Assert.Equal(4, counts["no_title"]!.GetValue<int>());
        Assert.Equal(2, counts["no_keyword"]!.GetValue<int>());
        Assert.Equal(1, counts["low_score"]!.GetValue<int>());
        Assert.Equal(2, counts["duplicate_description"]!.GetValue<int>());
        Assert.Equal(2, counts["duplicate_keyword"]!.GetValue<int>()); // bài tiếng Anh cùng từ khoá không tính
        Assert.Equal(1, counts["noindex"]!.GetValue<int>());

        var missing = await Read(host, "editor", "issues", """{"issue":"no_description"}""");
        Assert.Equal(3, missing["total"]!.GetValue<int>());
        Assert.Equal(new long[] { 3, 4, 6 }, ItemIds(missing));
        var english = await Read(host, "editor", "issues", """{"issue":"no_description","locale":"en"}""");
        Assert.Equal(new long[] { 4 }, ItemIds(english));
        var pages = await Read(host, "editor", "issues", """{"issue":"no_description","type":"page"}""");
        Assert.Equal(new long[] { 6 }, ItemIds(pages));
        var drafts = await Read(host, "editor", "issues", """{"issue":"no_description","status":"draft"}""");
        Assert.Equal(new long[] { 5 }, ItemIds(drafts));
        Assert.Equal("bad_issue", Problem(await Read(host, "editor", "issues", """{"issue":"nope"}""")));
        Assert.Contains("ecomcx-seo:ai.issue_noindex", overview["labels"]!["noindex"]!.GetValue<string>());
    }

    [PostgresFact]
    public async Task AiIssuePagingKeepsTheTrueTotal()
    {
        await using var host = await AiHostAsync();
        await host.SqlAsync("insert into posts (id, title, slug, type, author_id, status) select id, 'P' || id, 'p' || id, 'post', 2, 'publish' from generate_series(100, 169) id");
        var first = await Read(host, "editor", "issues", """{"issue":"no_keyword"}""");
        Assert.Equal(72, first["total"]!.GetValue<int>());
        Assert.Equal(30, first["items"]!.AsArray().Count);
        Assert.Equal(3, first["totalPages"]!.GetValue<int>());
        var last = await Read(host, "editor", "issues", """{"issue":"no_keyword","page":3}""");
        Assert.Equal(12, last["items"]!.AsArray().Count);
    }

    [PostgresFact]
    public async Task AiReadsFollowTheSamePermissionsAsTheBulkPage()
    {
        await using var host = await AiHostAsync();
        var mine = await Read(host, "author", "issues", """{"issue":"all","status":"all"}""");
        Assert.Equal(new long[] { 1, 5 }, ItemIds(mine));
        Assert.Equal("not_found", Problem(await Read(host, "author", "post-detail", """{"id":2}""")));
        foreach (var (name, input) in new[] { ("overview", "{}"), ("issues", "{}"), ("post-detail", """{"id":1}"""), ("conflicts", "{}"), ("link-ideas", """{"id":1}"""), ("redirects-list", "{}") })
            Assert.Equal("denied", Problem(await Read(host, "monitor", name, input)));
        Assert.Null((await Read(host, "monitor", "404-list"))["problem"]);
        Assert.Equal("denied", Problem(await Read(host, "author", "404-list")));

        using var scope = host.Services.CreateScope();
        Assert.Equal([Caps.Monitor404], Action(scope, "404-list").Capabilities);
        Assert.Equal([Caps.Redirects], Action(scope, "redirects-list").Capabilities);
        foreach (var name in new[] { "overview", "issues", "post-detail", "conflicts", "link-ideas" })
            Assert.Equal([Caps.Edit], Action(scope, name).Capabilities);
    }

    [PostgresFact]
    public async Task AiPostDetailExplainsTheScoreAndWhatGoogleIsGiven()
    {
        await using var host = await AiHostAsync();
        var byId = await Read(host, "editor", "post-detail", """{"id":2}""");
        Assert.Equal("Giày chạy bộ nữ - Shop", byId["shown"]!["title"]!.GetValue<string>());
        Assert.Equal("Mô tả chung", byId["shown"]!["description"]!.GetValue<string>());
        Assert.Equal(30, byId["storedScore"]!.GetValue<int>());
        var failed = byId["failed"]!.AsArray().Select(c => c!["id"]!.GetValue<string>()).ToList();
        Assert.Contains("length", failed);
        Assert.All(byId["failed"]!.AsArray(), c => Assert.NotEmpty(c!["why"]!.GetValue<string>()));
        var byTitle = await Read(host, "editor", "post-detail", """{"q":"tất chạy"}""");
        Assert.Equal(3, byTitle["id"]!.GetValue<long>());
        var several = await Read(host, "editor", "post-detail", """{"q":"giày chạy"}""");
        Assert.Null(several["id"]);
        Assert.Equal(2, several["matches"]!.AsArray().Count);
    }

    [PostgresFact]
    public async Task AiConflictsGroupPostsFightingForTheSameKeywordPerLocale()
    {
        await using var host = await AiHostAsync();
        var result = await Read(host, "editor", "conflicts", """{"kind":"keyword"}""");
        Assert.Equal(1, result["total"]!.GetValue<int>());
        var group = result["items"]![0]!;
        Assert.Equal("giày chạy bộ", group["value"]!.GetValue<string>());
        Assert.Equal(new long[] { 1, 2 }, group["posts"]!.AsArray().Select(p => p!["id"]!.GetValue<long>()).Order().ToArray());
    }

    [PostgresFact]
    public async Task AiLinkSuggestionsComeFromTextThatIsReallyThere()
    {
        await using var host = await AiHostAsync();
        var result = await Read(host, "editor", "link-ideas", """{"id":1}""");
        var only = Assert.Single(result["items"]!.AsArray());
        Assert.Equal(3, only!["id"]!.GetValue<long>());
        Assert.Equal("cách chọn tất chạy", only["anchor"]!.GetValue<string>());
        Assert.Equal("/tat-chay", only["path"]!.GetValue<string>());

        // Đã liên kết rồi thì không gợi ý lại
        await host.SqlAsync("""
            update posts set content = '{"blocks":[{"type":"html","data":{"html":"<p><a href=\"/tat-chay\">tất</a></p>"}}]}' where id = 1
            """);
        Assert.Empty((await Read(host, "editor", "link-ideas", """{"id":1}"""))["items"]!.AsArray());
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
        var notFound = await Read(host, "editor", "404-list");
        Assert.Equal(3, notFound["total"]!.GetValue<int>());
        Assert.Equal("/wp-login.php", notFound["items"]![0]!["uri"]!.GetValue<string>());
        Assert.True(notFound["items"]![0]!["probe"]!.GetValue<bool>());
        Assert.False(notFound["items"]![1]!["probe"]!.GetValue<bool>());

        var redirects = await Read(host, "editor", "redirects-list");
        Assert.Equal(4, redirects["total"]!.GetValue<int>());
        var problems = redirects["problems"]!.AsArray();
        Assert.Equal(2, problems.Count(p => p!["problem"]!.GetValue<string>() == "loop"));
        Assert.Single(problems, p => p!["problem"]!.GetValue<string>() == "chain");
        var found = await Read(host, "editor", "redirects-list", """{"search":"/x"}""");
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
        var list = await Read(host, "editor", "404-list");
        Assert.Equal(2, list["items"]![0]!["hits"]!.GetValue<long>());
    }
}
