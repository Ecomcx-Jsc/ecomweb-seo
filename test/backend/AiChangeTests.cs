using System.Reflection;
using System.Text.Json.Nodes;
using Cms.Plugin.Sdk.Ai;
using Cms.Plugin.Sdk.Contracts;
using Cms.Plugin.Sdk.Hooks;
using Cms.Plugin.Sdk.Services;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EcomcxSeo.Tests;

/// <summary>Việc đề xuất của AI: chỉ tạo mục chờ duyệt, kiểm chữ mô hình viết, giữ giá trị sẵn có, trả lại được.</summary>
public partial class PluginApiTests
{
    private sealed class Person(long id, params string[] caps) : ICurrentUser
    {
        public long? Id => id;
        public bool IsAuthenticated => true;
        public bool Can(string capability) => caps.Contains(capability);
        public bool Can(string capability, string objectType, long objectId) => Can(capability);
    }

    private static readonly Person Editor = new(2, Caps.Edit, Caps.Redirects, Caps.Monitor404, "edit_posts", "edit_others_posts", "edit_pages", "edit_others_pages");
    private static readonly Person Author = new(1, Caps.Edit, "edit_posts");
    private static readonly Person Admin = new(3, Caps.Settings);

    /// <summary>IContentWriter giả ghi vào bảng posts của ca kiểm.</summary>
    private static IContentWriter Writer(PluginHost host)
    {
        var writer = DispatchProxy.Create<IContentWriter, TestProxy>();
        ((TestProxy)(object)writer).InvokeMethod = (method, args) => method.Name switch
        {
            "GetPostAsync" => ReadPost(host, (long)args![0]!),
            "UpdatePostAsync" => WritePost(host, (long)args![0]!, (PostWrite)args[1]!),
            _ => throw new NotSupportedException(method.Name),
        };
        return writer;
    }

    private static async Task<PostDto?> ReadPost(PluginHost host, long id)
    {
        await using var conn = await host.Db.OpenAsync();
        var rows = await global::EcomcxSeo.Db.QueryAsync(conn, "select id, type, title, author_id, meta::text from posts where id = @id",
            r => new PostDto { Id = r.GetInt64(0), Type = r.GetString(1), Title = r.GetString(2), AuthorId = r.GetInt64(3), Meta = (JsonObject)JsonNode.Parse(r.GetString(4))! },
            CancellationToken.None, ("id", id));
        return rows.FirstOrDefault();
    }

    private static async Task<PostDto> WritePost(PluginHost host, long id, PostWrite input)
    {
        var post = (await ReadPost(host, id))!;
        foreach (var (key, value) in input.Meta!) post.Meta[key] = value?.DeepClone();
        await using var conn = await host.Db.OpenAsync();
        await global::EcomcxSeo.Db.ExecAsync(conn, "update posts set meta = @m::jsonb where id = @id", CancellationToken.None, ("m", post.Meta.ToJsonString()), ("id", id));
        return post;
    }

    private static Task<AiActionResult> Run(IAiAction action, ICurrentUser user, string input) =>
        action.RunAsync(new((JsonObject)JsonNode.Parse(input)!, user), CancellationToken.None);

    private static JsonObject Seo(PluginHost host, long id) => (JsonObject)ReadPost(host, id).GetAwaiter().GetResult()!.Meta["_ecx_seo"]!;

    private const string GoodTitle = "Cách chọn tất chạy bộ vừa chân, không phồng rộp";
    private const string GoodDescription = "Hướng dẫn chọn tất chạy bộ theo chất liệu, độ dày và cỡ chân để chạy êm, thoáng khí và hạn chế phồng rộp khi chạy đường dài.";

    [PostgresFact]
    public async Task SeoEditProposesWithoutWritingAndKeepsExistingFields()
    {
        await using var host = await AiHostAsync();
        var action = new SeoEditAction(host.Db);
        var result = await Run(action, Editor, $$"""
            {"items":[
              {"postId":3,"title":"{{GoodTitle}}","description":"{{GoodDescription}}","keywords":["tất chạy"]},
              {"postId":1,"title":"Một tiêu đề khác đủ dài để qua kiểm tra","description":"{{GoodDescription}} Bản hai."}
            ]}
            """);
        var changes = result.Changes!;
        var only = Assert.Single(changes);
        Assert.Equal(("ecomcx-seo/post-seo", "3"), (only.Kind, only.Target));
        Assert.Equal(GoodTitle, only.After!["title"]!.GetValue<string>());
        // bài 1 đã có tiêu đề và mô tả: giữ nguyên trừ khi được yêu cầu ghi đè
        Assert.Equal(2, result.Data!["skipped"]!.AsArray().Count);
        Assert.Null((await ReadPost(host, 3))!.Meta["_ecx_seo"]);
        Declared(result.Data, action.OutputSchema, "seo-edit");
        Assert.All(result.Data!["skipped"]!.AsArray(), x => Assert.StartsWith("⟦ecomcx-seo:ai.field_", x!["field"]!.GetValue<string>()));
        Assert.StartsWith("⟦ecomcx-seo:ai.", result.Data!["note"]!.GetValue<string>());

        var replaced = await Run(action, Editor, """{"overwrite":true,"items":[{"postId":1,"title":"Một tiêu đề khác đủ dài để qua kiểm tra"}]}""");
        Assert.Single(replaced.Changes!);
    }

    [PostgresFact]
    public async Task SeoEditRejectsBadLengthDuplicatesAndPostsOfOthers()
    {
        await using var host = await AiHostAsync();
        var action = new SeoEditAction(host.Db);
        var result = await Run(action, Editor, $$"""
            {"items":[
              {"postId":3,"title":"Ngắn"},
              {"postId":4,"description":"{{GoodDescription}}"},
              {"postId":5,"description":"{{GoodDescription}}"},
              {"postId":6,"keywords":["a","b","c","d","e","f"]},
              {"postId":999,"title":"{{GoodTitle}}"}
            ]}
            """);
        // bài 5 khác ngôn ngữ với bài 4 nên chỉ trùng khi cùng ngôn ngữ
        Assert.Equal(new[] { "4", "5" }, result.Changes!.Select(c => c.Target).Order().ToArray());
        var rejected = result.Data!["rejected"]!.AsArray().Select(r => r!["postId"]!.GetValue<long>()).Order().ToArray();
        Assert.Equal(new long[] { 3, 6, 999 }, rejected);
        Declared(result.Data, action.OutputSchema, "seo-edit");
        Assert.All(result.Data!["rejected"]!.AsArray(), x => Assert.StartsWith("⟦ecomcx-seo:ai.", x!["why"]!.GetValue<string>()));

        var twice = await Run(action, Editor, $$"""{"items":[{"postId":3,"description":"{{GoodDescription}}"},{"postId":5,"description":"{{GoodDescription}}"}]}""");
        Assert.Single(twice.Changes!);
        var existing = await Run(action, Editor, """{"overwrite":true,"items":[{"postId":3,"keywords":["Giày chạy bộ"]}]}""");
        Assert.Null(existing.Changes);

        var foreign = await Run(action, Author, $$"""{"items":[{"postId":3,"title":"{{GoodTitle}}"}]}""");
        Assert.Null(foreign.Changes);
        Assert.Single(foreign.Data!["rejected"]!.AsArray());
    }

    [PostgresFact]
    public async Task PostSeoChangeAppliesMergedChecksPermissionAndReverts()
    {
        await using var host = await AiHostAsync();
        var kind = new PostSeoKind(Writer(host));
        var after = kind.Validate("2", JsonNode.Parse("""{"title":"Giày chạy bộ nữ êm chân cho người mới tập","noindex":true}"""));
        var (before, label) = await kind.ReadAsync("2", after, Editor, default);
        Assert.Equal("Giày chạy bộ nữ", label);
        var item = new AiChangeItem(kind.Kind, "2", before, after);
        Assert.True(kind.Permits(item, Editor));
        Assert.False(kind.Permits(item, Admin));
        await Assert.ThrowsAsync<AiChangeForbiddenException>(() => kind.ApplyAsync(item, Author, default));

        var undo = await kind.ApplyAsync(item, Editor, default);
        Assert.Equal("Mô tả chung", Seo(host, 2)["description"]!.GetValue<string>()); // ô không đụng tới còn nguyên
        Assert.Equal(30, Seo(host, 2)["score"]!.GetValue<int>());
        Assert.True(Seo(host, 2)["robots"]!["noindex"]!.GetValue<bool>());
        await kind.RevertAsync(item with { Before = undo }, Editor, default);
        Assert.False(Seo(host, 2).ContainsKey("title"));
        Assert.False((Seo(host, 2)["robots"] as JsonObject)?.ContainsKey("noindex") ?? false);
        Assert.Throws<AiChangeRejectedException>(() => kind.Validate("2", JsonNode.Parse("""{"score":100}""")));
    }

    [PostgresFact]
    public async Task RedirectProposalsFrom404AreValidatedAppliedAndUndone()
    {
        await using var host = await AiHostAsync();
        await host.SqlAsync("""
            insert into ecx_seo_404 (uri, hits) values ('/giay-cu', 40);
            insert into ecx_seo_redirects (sources, target) values ('[{"pattern":"/b","comparison":"exact","ignoreCase":true}]', '/a');
            """);
        var action = new RedirectEditAction(host.Db, host.Options);
        var result = await Run(action, Editor, """
            {"items":[
              {"sources":["/giay-cu"],"target":"/giay-nu"},
              {"sources":["/a"],"target":"/b"},
              {"id":1,"status":"inactive"}
            ]}
            """);
        Assert.Equal(2, result.Changes!.Count);
        Assert.Single(result.Data!["rejected"]!.AsArray()); // /a → /b tạo vòng lặp
        Declared(result.Data, action.OutputSchema, "redirect-edit");
        var noRight = await Run(action, Author, """{"items":[{"sources":["/x"],"target":"/y"}]}""");
        Assert.Null(noRight.Changes);

        var kind = new RedirectKind(host.Db, host.Options, Noop<IHookBus>());
        var create = result.Changes![0];
        var after = kind.Validate(create.Target, create.After);
        var (before, _) = await kind.ReadAsync(create.Target, after, Editor, default);
        var undo = await kind.ApplyAsync(new(kind.Kind, create.Target, before, after), Editor, default);
        await using var conn = await host.Db.OpenAsync();
        Assert.Equal(2, await global::EcomcxSeo.Db.ScalarAsync<long>(conn, "select count(*) from ecx_seo_redirects", default));
        await kind.RevertAsync(new(kind.Kind, create.Target, undo, after), Editor, default);
        Assert.Equal(1, await global::EcomcxSeo.Db.ScalarAsync<long>(conn, "select count(*) from ecx_seo_redirects", default));

        var disable = result.Changes![1];
        var off = kind.Validate(disable.Target, disable.After);
        var (was, _) = await kind.ReadAsync(disable.Target, off, Editor, default);
        var back = await kind.ApplyAsync(new(kind.Kind, disable.Target, was, off), Editor, default);
        Assert.Equal("inactive", await global::EcomcxSeo.Db.ScalarAsync<string>(conn, "select status from ecx_seo_redirects where id = 1", default));
        await kind.RevertAsync(new(kind.Kind, disable.Target, back, off), Editor, default);
        Assert.Equal("active", await global::EcomcxSeo.Db.ScalarAsync<string>(conn, "select status from ecx_seo_redirects where id = 1", default));
    }

    [PostgresFact]
    public async Task TitleTemplateChangeNeedsSettingsRightAndKeepsOtherSettings()
    {
        await using var host = await AiHostAsync();
        var action = new TitleTemplateAction(host.Options);
        var bad = await Run(action, Admin, """{"type":"post","title":"Cửa hàng %sitename%"}""");
        Assert.Null(bad.Changes); // thiếu %title% thì mọi bài trùng tiêu đề
        var result = await Run(action, Admin, """{"type":"post","title":"%title% | %sitename%"}""");
        var change = Assert.Single(result.Changes!);
        Declared(result.Data, action.OutputSchema, "title-template");

        var kind = new TitleTemplateKind(host.Options, host.Db, Noop<IHookBus>());
        var item = new AiChangeItem(kind.Kind, change.Target, null, change.After);
        Assert.False(kind.Permits(item, Editor));
        var (before, _) = await kind.ReadAsync("post", change.After!, Admin, default);
        var undo = await kind.ApplyAsync(item with { Before = before }, Admin, default);
        var saved = await SeoSettings.LoadAsync(host.Options, default);
        Assert.Equal("%title% | %sitename%", saved["titles"]!["postTypes"]!["post"]!["title"]!.GetValue<string>());
        await kind.RevertAsync(item with { Before = undo }, Admin, default);
        saved = await SeoSettings.LoadAsync(host.Options, default);
        Assert.Equal("", SeoSettings.Str(saved["titles"]!["postTypes"]!["post"]?["title"]));
    }

    private static readonly string[] ReadNames = ["404-list", "conflicts", "issues", "link-ideas", "overview", "post-detail", "redirects-list"];
    private static readonly string[] WriteNames = ["redirect-edit", "seo-edit", "title-template"];

    [Fact]
    public void ThePluginRegistersItsAiActionsAndChangeKinds()
    {
        var services = new ServiceCollection();
        new EcomcxSeoPlugin().ConfigureServices(services);
        Assert.Equal(10, services.Count(s => s.ServiceType == typeof(IAiAction)));
        Assert.Equal(3, services.Count(s => s.ServiceType == typeof(IAiChangeKind)));
    }

    [PostgresFact]
    public async Task EveryActionIsNamedBoundToARightAndReplacesTheSameListFoundByScanning()
    {
        await using var host = await AiHostAsync();
        using var scope = host.Services.CreateScope();
        var actions = scope.ServiceProvider.GetServices<IAiAction>().ToList();
        Assert.Equal(ReadNames.Concat(WriteNames).Select(n => "ecomcx-seo." + n).Order(), actions.Select(a => a.Id).Order());
        foreach (var action in actions)
        {
            Assert.NotEmpty(action.Capabilities);
            Assert.StartsWith("⟦ecomcx-seo:ai.", action.Description);
            Assert.StartsWith("⟦ecomcx-seo:ai.", action.DisplayName);
            Assert.Equal(WriteNames.Contains(action.Id["ecomcx-seo.".Length..]) ? AiRisk.Write : AiRisk.Read, action.Risk);
        }
        // Core hides a scanned list "slug/name" when the plugin declares "slug.name-list": chat must not offer both
        var routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(e => e.RoutePattern.RawText!.TrimStart('/')).ToList();
        Assert.DoesNotContain(routes, path => path.StartsWith("ai/", StringComparison.Ordinal));
        foreach (var list in new[] { "404", "redirects" })
        {
            Assert.Contains(list, routes);
            Assert.Contains(actions, a => a.Id == $"ecomcx-seo.{list}-list");
        }
    }

    [Fact]
    public void TheManifestDeclaresTheContractAndACoreThatAcceptsTheRegistrations()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "plugin.json"))) folder = folder.Parent;
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder!.FullName, "plugin.json")));
        Assert.Equal(AiContract.Version, AiDataSpec.ContractOf(manifest.RootElement.GetProperty("ai")));
        Assert.Equal(">=1.60.0 <2.0.0", manifest.RootElement.GetProperty("requires").GetProperty("cms").GetString());
    }
}
