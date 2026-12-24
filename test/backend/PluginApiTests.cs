using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cms.Plugin.Sdk;
using Cms.Plugin.Sdk.Contracts;
using Cms.Plugin.Sdk.Hooks;
using Cms.Plugin.Sdk.Registry;
using Cms.Plugin.Sdk.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EcomcxSeo.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SEO_TEST_POSTGRES") is not { Length: > 0 })
            Skip = "Set SEO_TEST_POSTGRES to a PostgreSQL test connection string.";
    }
}

public partial class PluginApiTests
{
    [PostgresFact]
    public async Task ReloadPreservesExplicitFalseAndDynamicBooleanTaxonomies()
    {
        await using var host = await PluginHost.StartAsync();
        using var admin = host.Client("admin");
        var settings = await Settings(admin);
        await Save(admin, settings, """{"titles":{"postTypes":{"post":{"noindex":true}}}}""");
        settings = await Settings(admin);
        Assert.True(settings["titles"]!["postTypes"]!["post"]!["noindex"]!.GetValue<bool>());

        await Save(admin, settings, """
            {"titles":{"postTypes":{"post":{"noindex":false}}},
             "sitemap":{"taxonomies":{"category":false,"product_cat":true,"invalid":"false"}},
             "modules":{"analytics":true,"linkCounter":false}}
            """);
        settings = await Settings(admin);
        Assert.False(settings["titles"]!["postTypes"]!["post"]!["noindex"]!.GetValue<bool>());
        Assert.False(settings["sitemap"]!["taxonomies"]!["category"]!.GetValue<bool>());
        Assert.False(settings["sitemap"]!["taxonomies"]!["post_tag"]!.GetValue<bool>());
        Assert.True(settings["sitemap"]!["taxonomies"]!["product_cat"]!.GetValue<bool>());
        Assert.Null(settings["sitemap"]!["taxonomies"]!["invalid"]);
        Assert.True(settings["modules"]!["analytics"]!.GetValue<bool>());
        Assert.False(settings["modules"]!["linkCounter"]!.GetValue<bool>());

        await Save(admin, settings, """{"titles":{"postTypes":{"post":{"noindex":null}}},"sitemap":{"taxonomies":{"category":true}}}""");
        settings = await Settings(admin);
        Assert.False(((JsonObject)settings["titles"]!["postTypes"]!["post"]!).ContainsKey("noindex"));
        Assert.True(settings["sitemap"]!["taxonomies"]!["category"]!.GetValue<bool>());
    }

    [PostgresFact]
    public async Task ConcurrentSettingsRejectStaleVersionAndIndexNowWritesKeepSettings()
    {
        await using var host = await PluginHost.StartAsync();
        using var admin = host.Client("admin");
        var settings = await Settings(admin);
        var writes = await Task.WhenAll(
            Write(admin, settings, """{"general":{"separator":"|"}}"""),
            Write(admin, settings, """{"sitemap":{"taxonomies":{"category":false}}}"""));
        Assert.Single(writes, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(writes, r => r.StatusCode == HttpStatusCode.Conflict);

        var latest = await Settings(admin);
        var rejectedPatch = writes[0].StatusCode == HttpStatusCode.Conflict
            ? """{"general":{"separator":"|"}}"""
            : """{"sitemap":{"taxonomies":{"category":false}}}""";
        using var keyResponse = await admin.PostAsync("/indexnow/regenerate", null);
        keyResponse.EnsureSuccessStatusCode();
        var key = (await keyResponse.Content.ReadFromJsonAsync<JsonObject>())!["key"]!.GetValue<string>();
        await Save(admin, latest, rejectedPatch);
        var reloaded = await Settings(admin);
        Assert.Equal("|", reloaded["general"]!["separator"]!.GetValue<string>());
        Assert.False(reloaded["sitemap"]!["taxonomies"]!["category"]!.GetValue<bool>());
        Assert.Equal(key, (await admin.GetFromJsonAsync<JsonObject>("/indexnow/key"))!["key"]!.GetValue<string>());
        foreach (var response in writes) response.Dispose();
    }

    [PostgresFact]
    public async Task NotFoundHitsAreBatchedSampledForBotsAndExpireByAge()
    {
        await using var host = await PluginHost.StartAsync();
        var db = host.Db;
        var options = host.Options;
        Monitor404.DiscardPending();
        var flushes = 0;
        Task Flush() { Interlocked.Increment(ref flushes); return Task.CompletedTask; }
        for (var i = 0; i < 5; i++) Monitor404.Record("/missing", "https://ref.example/", null, null, false, Flush);
        for (var i = 0; i < 2000; i++) Monitor404.Record("/bot-target", null, null, null, true, Flush);
        for (var i = 0; i < 4; i++) Monitor404.Record("/rare-bot", null, null, null, true, Flush);
        await Monitor404.FlushAsync(db, options, CancellationToken.None);
        await host.SqlAsync($"insert into {Monitor404.Table} (uri, hits, first_seen, last_seen) values ('/ancient', 3, now() - interval '400 days', now() - interval '400 days')");
        Monitor404.Record("/missing", null, null, null, false, Flush);
        Monitor404.ForceCleanup();
        await Monitor404.FlushAsync(db, options, CancellationToken.None);

        using var admin = host.Client("admin");
        var list = (await admin.GetFromJsonAsync<JsonObject>("/404?sort=hits"))!;
        var rows = list["items"]!.AsArray().ToDictionary(r => r!["uri"]!.GetValue<string>(), r => r!["hits"]!.GetValue<long>());
        Assert.Equal(6, rows["/missing"]);
        Assert.InRange(rows["/bot-target"], 1000, 3500); // 10 exact + ~1990/10 samples ×10
        Assert.False(rows.ContainsKey("/ancient"));
        Assert.Equal(4, rows["/rare-bot"]);
        Assert.Equal("https://ref.example/", list["items"]!.AsArray().First(r => r!["uri"]!.GetValue<string>() == "/missing")!["referer"]!.GetValue<string>());
        Assert.True(Monitor404.IsBot("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)"));
        Assert.False(Monitor404.IsBot("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Safari/604.1"));
    }

    [PostgresFact]
    public async Task DashboardAndBulkFilterEveryPublicTypeInSql()
    {
        await using var host = await PluginHost.StartAsync();
        await host.SqlAsync("""
            create table posts (id bigint primary key, title text not null, slug text not null, type text not null, author_id bigint,
                status text not null, excerpt text, meta jsonb not null, updated_at timestamptz not null default now(),
                published_at timestamptz, created_at timestamptz not null default now());
            insert into posts (id, title, slug, type, author_id, status, excerpt, meta) values
                (1, 'Good post', 'good', 'post', 1, 'publish', '', '{"_ecx_seo":{"score":90,"description":"d","focusKeywords":["a"]}}'),
                (2, 'Product 100%', 'product', 'product', 2, 'publish', '', '{"_ecx_seo":{"score":"oops"}}'),
                (3, 'Draft page', 'draft', 'page', 1, 'draft', '', '{}');
            insert into posts (id, title, slug, type, author_id, status, excerpt, meta)
                select id, 'Old post ' || id, 'old-' || id, 'post', 2, 'publish', null, '{"_ecx_seo":{"score":30}}' from generate_series(10, 40) id;
            """);
        using var admin = host.Client("admin");
        var dash = (await admin.GetFromJsonAsync<JsonObject>("/dashboard?types=post,page,product,Bad Type"))!["posts"]!;
        Assert.Equal(33, dash["total"]!.GetValue<long>());
        Assert.Equal(1, dash["good"]!.GetValue<long>());
        Assert.Equal(31, dash["bad"]!.GetValue<long>());
        Assert.Equal(1, dash["unscored"]!.GetValue<long>());
        Assert.Equal(32, dash["noDescription"]!.GetValue<long>());
        var fallback = (await admin.GetFromJsonAsync<JsonObject>("/dashboard"))!["posts"]!;
        Assert.Equal(32, fallback["total"]!.GetValue<long>());

        using var editor = host.Client("editor");
        var second = (await editor.GetFromJsonAsync<JsonObject>("/bulk?type=post&filter=low&page=2"))!["result"]!;
        Assert.Equal(31, second["total"]!.GetValue<long>());
        Assert.Equal(2, second["totalPages"]!.GetValue<int>());
        Assert.Equal(6, second["items"]!.AsArray().Count);
        var search = (await editor.GetFromJsonAsync<JsonObject>("/bulk?type=product&search=100%25"))!["result"]!;
        Assert.Equal(1, search["total"]!.GetValue<long>());
        var noMatch = (await editor.GetFromJsonAsync<JsonObject>("/bulk?type=product&search=10_"))!["result"]!;
        Assert.Equal(0, noMatch["total"]!.GetValue<long>());

        using var author = host.Client("author");
        var own = (await author.GetFromJsonAsync<JsonObject>("/bulk?type=post"))!["result"]!;
        Assert.Equal(1, own["total"]!.GetValue<long>());
        using var denied = await author.GetAsync("/bulk?type=page");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [PostgresFact]
    public async Task KeywordCheckFiltersBeforeTheLimitAndChecksTheAuthorsPermissions()
    {
        await using var host = await PluginHost.StartAsync();
        await host.SqlAsync("""
            create table posts (id bigint primary key, title text not null, type text not null, author_id bigint,
                status text not null, password text, meta jsonb not null, updated_at timestamptz not null default now());
            insert into posts (id, title, type, author_id, status, password, meta) values
                (1, 'Own private post', 'post', 1, 'private', null, '{"_ecx_seo":{"focusKeywords":["match"]}}'),
                (2, 'Another user’s private post', 'post', 2, 'private', null, '{"_ecx_seo":{"focusKeywords":["match"]}}'),
                (3, 'Own unpublished page', 'page', 1, 'draft', null, '{"_ecx_seo":{"focusKeywords":["match"]}}'),
                (4, 'Public post', 'post', 2, 'publish', null, '{"_ecx_seo":{"focusKeywords":["match"]}}'),
                (5, 'Password-protected post', 'post', 2, 'publish', 'locked', '{"_ecx_seo":{"focusKeywords":["match"]}}'),
                (6, 'Another user’s draft', 'post', 2, 'draft', null, '{"_ecx_seo":{"focusKeywords":["match"]}}');
            insert into posts (id, title, type, author_id, status, meta)
                select id, 'Private result ' || id, 'post', 2, 'private', '{"_ecx_seo":{"focusKeywords":["match"]}}'
                from generate_series(10, 65) id;
            """);
        using var author = host.Client("author");
        using var editor = host.Client("editor");
        using var noSeo = host.Client("monitor");
        using var denied = await noSeo.GetAsync("/keyword-check?kw=match");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var authorMatches = await author.GetFromJsonAsync<JsonObject>("/keyword-check?kw=match");
        Assert.Equal(new long[] { 1, 4 }, Ids(authorMatches!).Order());
        var editorMatches = await editor.GetFromJsonAsync<JsonObject>("/keyword-check?kw=match");
        Assert.Equal(5, Ids(editorMatches!).Count());
        Assert.All(Ids(editorMatches!), id => Assert.True(id >= 10));
        var excluded = await author.GetFromJsonAsync<JsonObject>("/keyword-check?kw=match&exclude=1");
        Assert.Equal(new long[] { 4 }, Ids(excluded!));
        var hidden = await author.GetFromJsonAsync<JsonObject>("/keyword-check?kw=does-not-match");
        Assert.False(hidden!["used"]!.GetValue<bool>());
    }

    [PostgresFact]
    public async Task Converting404RequiresBothPermissionsAndDeletesOnlyAcceptedRows()
    {
        await using var host = await PluginHost.StartAsync();
        await host.SqlAsync("insert into ecx_seo_404 (id, uri) values (1, '/target'), (2, '/missing')");
        using var monitorOnly = host.Client("monitor");
        using var redirectsOnly = host.Client("redirects");
        using var editor = host.Client("editor");
        var body = new { ids = new[] { 1, 2 }, target = "/target", type = 301 };
        Assert.Equal(HttpStatusCode.Forbidden, (await monitorOnly.PostAsJsonAsync("/404/redirect", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await redirectsOnly.PostAsJsonAsync("/404/redirect", body)).StatusCode);
        var result = await editor.PostAsJsonAsync("/404/redirect", body);
        result.EnsureSuccessStatusCode();
        Assert.Equal(1, (await result.Content.ReadFromJsonAsync<JsonObject>())!["sources"]!.GetValue<int>());
        var left = await editor.GetFromJsonAsync<JsonObject>("/404");
        Assert.Equal("/target", Assert.Single(left!["items"]!.AsArray())!["uri"]!.GetValue<string>());

        // Force deletion to fail after inserting the redirect. PostgreSQL must roll back both.
        await host.SqlAsync("""
            insert into ecx_seo_404 (id, uri) values (3, '/blocked');
            create function fail_delete() returns trigger language plpgsql as $$
              begin raise exception 'Test rollback after a redirect insert'; end;
            $$;
            create trigger fail_delete before delete on ecx_seo_404 for each row execute function fail_delete();
            """);
        using var failed = await editor.PostAsJsonAsync("/404/redirect", new { ids = new[] { 3 }, target = "/target", type = 301 });
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        var rules = await editor.GetFromJsonAsync<JsonObject>("/redirects");
        Assert.Single(rules!["items"]!.AsArray());
        var remaining = await editor.GetFromJsonAsync<JsonObject>("/404");
        Assert.Contains(remaining!["items"]!.AsArray(), row => row!["uri"]!.GetValue<string>() == "/blocked");
    }

    [PostgresFact]
    public async Task CsvPreviewReportsDuplicatesAndExportKeepsGroupedSourcesAndCase()
    {
        await using var host = await PluginHost.StartAsync();
        using var admin = host.Client("admin");
        const string file = "source,target,type,comparison,status,ignore_case,rule\n/Old,/new,301,exact,active,false,7\n/older,/new,301,exact,active,true,7\n/x,/y\n/X,/z\n,/broken\n";
        using var preview = await admin.PostAsJsonAsync("/redirects/import", new { csv = file, dryRun = true });
        var dry = (await preview.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(2, dry["added"]!.GetValue<int>());
        Assert.Equal(1, dry["duplicateCount"]!.GetValue<int>());
        Assert.Equal(5, dry["duplicates"]!.AsArray()[0]!["line"]!.GetValue<int>());
        Assert.Equal(6, dry["errors"]!.AsArray()[0]!["line"]!.GetValue<int>());
        var empty = (await admin.GetFromJsonAsync<JsonObject>("/redirects/export"))!;
        Assert.Equal(0, empty["count"]!.GetValue<int>());

        using var real = await admin.PostAsJsonAsync("/redirects/import", new { csv = file });
        Assert.Equal(2, (await real.Content.ReadFromJsonAsync<JsonObject>())!["added"]!.GetValue<int>());
        var export = (await admin.GetFromJsonAsync<JsonObject>("/redirects/export"))!;
        Assert.Equal(2, export["count"]!.GetValue<int>());
        var lines = export["csv"]!.GetValue<string>().Trim().Split('\n');
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("/Old,/new,301,exact,active,false,", lines[1]);
        Assert.Equal(lines[1].Split(',')[6], lines[2].Split(',')[6]);

        using var again = await admin.PostAsJsonAsync("/redirects/import", new { csv = export["csv"]!.GetValue<string>(), dryRun = true });
        var repeat = (await again.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(0, repeat["added"]!.GetValue<int>());
        Assert.Equal(3, repeat["duplicateCount"]!.GetValue<int>());
    }

    [PostgresFact]
    public async Task CsvAndLegacyImportsUseTheSameRedirectValidation()
    {
        await using var host = await PluginHost.StartAsync();
        using var admin = host.Client("admin");
        using var csv = await admin.PostAsJsonAsync("/redirects/import", new { csv = "/a,/b\n/b,/a\n/c,ftp://elsewhere.example\n" });
        csv.EnsureSuccessStatusCode();
        var imported = await csv.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, imported!["added"]!.GetValue<int>());
        Assert.Equal(2, imported["skipped"]!.GetValue<int>());

        await host.SqlAsync("""
            create table plugin_redirects (source text, target text, status_code int, hits bigint default 0,
                is_auto bool default false, created_at timestamptz default now(), last_hit_at timestamptz);
            insert into plugin_redirects (source,target,status_code) values
                ('/b','/a',301), ('/c','ftp://elsewhere.example',301), ('/d/','/new?campaign=one#anchor',302);
            """);
        using var legacy = await admin.PostAsync("/tools/legacy-redirects", null);
        legacy.EnsureSuccessStatusCode();
        var moved = await legacy.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, moved!["affected"]!.GetValue<int>());
        Assert.Equal(2, moved["skipped"]!.GetValue<int>());
        using var repeated = await admin.PostAsync("/tools/legacy-redirects", null);
        Assert.Equal(0, (await repeated.Content.ReadFromJsonAsync<JsonObject>())!["affected"]!.GetValue<int>());
        using var test = await admin.PostAsJsonAsync("/redirects/test", new { path = "/d?utm=search" });
        var match = await test.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("/new?campaign=one&utm=search#anchor", match!["target"]!.GetValue<string>());
        Assert.Equal(Redirects.StatusCodes()[302], match["type"]!.GetValue<int>());
    }

    private static IEnumerable<long> Ids(JsonObject result) => result["posts"]!.AsArray().Select(row => row!["id"]!.GetValue<long>());
    private static async Task<JsonObject> Settings(HttpClient client) => (await client.GetFromJsonAsync<JsonObject>("/settings"))!;
    private static Task<HttpResponseMessage> Write(HttpClient client, JsonObject settings, string patch) =>
        client.PutAsJsonAsync("/settings", new { baseVersion = settings["_version"]!.GetValue<string>(), patch = JsonNode.Parse(patch) });
    private static async Task Save(HttpClient client, JsonObject settings, string patch)
    {
        using var response = await Write(client, settings, patch);
        response.EnsureSuccessStatusCode();
    }

    private sealed class PluginHost(IHost app, NpgsqlDataSource dataSource, string schema, string connection) : IAsyncDisposable
    {
        public static async Task<PluginHost> StartAsync()
        {
            var connection = Environment.GetEnvironmentVariable("SEO_TEST_POSTGRES")!;
            var schema = "seo_" + Guid.NewGuid().ToString("N");
            await using (var root = NpgsqlDataSource.Create(connection))
            await using (var command = root.CreateCommand($"create schema {schema}"))
                await command.ExecuteNonQueryAsync();
            var dataSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString);
            var migrations = new List<string>();
            var app = new HostBuilder()
                .ConfigureWebHost(web => web.UseTestServer().ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddHttpClient();
                    services.AddHttpContextAccessor();
                    services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuth>("test", _ => { });
                    services.AddAuthorization();
                    services.AddScoped<ICurrentUser, TestUser>();
                    services.AddSingleton<IContentReader, TestContent>();
                    services.AddSingleton<IDbConnectionFactory>(new TestDb(dataSource));
                    services.AddSingleton<IOptionStore>(new TestOptions(dataSource));
                    services.AddSingleton(Noop<IHookBus>());
                    new EcomcxSeoPlugin().ConfigureServices(services);
                }).Configure(app =>
                {
                    app.Use(async (http, next) =>
                    {
                        try { await next(http); }
                        catch (PostgresException e) when (e.MessageText == "Test rollback after a redirect insert")
                        {
                            http.Response.StatusCode = 500;
                        }
                    });
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints =>
                    {
                        var registry = new Registrations(endpoints, migrations);
                        var context = DispatchProxy.Create<IPluginContext, TestProxy>();
                        ((TestProxy)(object)context).InvokeMethod = (method, _) => method.Name switch
                        {
                            "get_Endpoints" or "get_Migrations" => registry,
                            var getter when getter.StartsWith("get_", StringComparison.Ordinal) => Noop(method.ReturnType),
                            _ => null,
                        };
                        new EcomcxSeoPlugin().Register(context);
                    });
                })).Build();
            var host = new PluginHost(app, dataSource, schema, connection);
            try
            {
                await app.StartAsync();
                await host.SqlAsync("create table options (key text primary key, value jsonb not null, autoload boolean not null)");
                foreach (var sql in migrations) await host.SqlAsync(sql);
                return host;
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }
        }

        public IDbConnectionFactory Db => app.Services.GetRequiredService<IDbConnectionFactory>();
        public IOptionStore Options => app.Services.GetRequiredService<IOptionStore>();
        public IServiceProvider Services => app.Services;

        public HttpClient Client(string role)
        {
            var client = app.GetTestClient();
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
            return client;
        }

        public async Task SqlAsync(string sql)
        {
            await using var command = dataSource.CreateCommand(sql);
            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            app.Dispose();
            await dataSource.DisposeAsync();
            await using var root = NpgsqlDataSource.Create(connection);
            await using var command = root.CreateCommand($"drop schema {schema} cascade");
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class Registrations(IEndpointRouteBuilder app, List<string> migrations) : IEndpointRegistry, IMigrationRegistry
    {
        public void Map(Action<IEndpointRouteBuilder> map) => map(app);
        public void Add(string id, string upSql, string? downSql = null) => migrations.Add(upSql);
    }

    private static T Noop<T>() where T : class => (T)Noop(typeof(T));
    private static object Noop(Type type) => DispatchProxy.Create(type, typeof(TestProxy));

    public class TestProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> InvokeMethod { get; set; } = (method, _) =>
            method.ReturnType == typeof(Task) ? Task.CompletedTask : null;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => InvokeMethod(targetMethod!, args);
    }

    private sealed class TestDb(NpgsqlDataSource dataSource) : IDbConnectionFactory
    {
        public async Task<DbConnection> OpenAsync(CancellationToken ct = default) => await dataSource.OpenConnectionAsync(ct);
    }

    private sealed class TestOptions(NpgsqlDataSource dataSource) : IOptionStore
    {
        public async Task<JsonNode?> GetAsync(string key, CancellationToken ct = default)
        {
            await using var conn = await dataSource.OpenConnectionAsync(ct);
            var raw = await Db.ScalarAsync<string>(conn, "select value::text from options where key = @key", ct, ("key", key));
            return raw is null ? null : JsonNode.Parse(raw);
        }

        public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default) =>
            (await GetAsync(key, ct)).Deserialize<T>();

        public async Task SetAsync(string key, object? value, bool autoload = true, CancellationToken ct = default)
        {
            await using var conn = await dataSource.OpenConnectionAsync(ct);
            await Db.ExecAsync(conn, """
                insert into options (key, value, autoload) values (@key, @value::jsonb, @auto)
                on conflict (key) do update set value = excluded.value, autoload = excluded.autoload
                """, ct, ("key", key), ("value", JsonSerializer.Serialize(value)), ("auto", autoload));
        }

        public async Task DeleteAsync(string key, CancellationToken ct = default)
        {
            await using var conn = await dataSource.OpenConnectionAsync(ct);
            await Db.ExecAsync(conn, "delete from options where key = @key", ct, ("key", key));
        }
    }

    private sealed class TestContent : IContentReader
    {
        public Task<PostDto?> GetPostAsync(long id, CancellationToken ct = default) =>
            Task.FromResult(id == 4 ? new PostDto { Id = 4, Title = "Public post", Type = "post" } : null);
        public Task<PostDto?> GetPostBySlugAsync(string type, string slug, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<PostDto>> QueryPostsAsync(string type = "post", int limit = 10, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static string[] RoleCaps(string role) => role switch
        {
            "admin" => [Caps.Edit, Caps.Settings, Caps.Monitor404, Caps.Redirects],
            "editor" => [Caps.Edit, Caps.Monitor404, Caps.Redirects, "edit_posts", "edit_others_posts", "edit_pages", "edit_others_pages", "edit_product", "edit_others_product"],
            "author" => [Caps.Edit, "edit_posts"],
            "monitor" => [Caps.Monitor404],
            "redirects" => [Caps.Redirects],
            _ => [],
        };

    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            var caps = RoleCaps(role);
            var claims = caps.Select(cap => new Claim(CmsClaimTypes.Capability, cap))
                .Append(new Claim(CmsClaimTypes.UserId, role == "author" ? "1" : "2"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")), "test")));
        }
    }

    private sealed class TestUser(IHttpContextAccessor accessor) : ICurrentUser
    {
        private ClaimsPrincipal User => accessor.HttpContext!.User;
        public long? Id => long.TryParse(User.FindFirstValue(CmsClaimTypes.UserId), out var id) ? id : null;
        public bool IsAuthenticated => User.Identity?.IsAuthenticated is true;
        public bool Can(string capability) => User.HasClaim(CmsClaimTypes.Capability, capability);
        public bool Can(string capability, string objectType, long objectId) => Can(capability);
    }
}
