using System.Text.Json.Nodes;
using Cms.Plugin.Sdk.Ai;
using Cms.Plugin.Sdk.Localization;
using Cms.Plugin.Sdk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace EcomcxSeo;

internal static partial class AiViews
{
    public static void AddTo(IServiceCollection services)
    {
        services.AddScoped<IAiAction, OverviewAction>();
        services.AddScoped<IAiAction, IssuesAction>();
        services.AddScoped<IAiAction, PostDetailAction>();
        services.AddScoped<IAiAction, ConflictsAction>();
        services.AddScoped<IAiAction, LinkIdeasAction>();
        services.AddScoped<IAiAction, NotFoundListAction>();
        services.AddScoped<IAiAction, RedirectListAction>();
    }

    private static string? Str(JsonNode? n) => AiChanges.Text(n);
    private static long? Num(JsonNode? n) => AiChanges.Number(n);
    private static int? Page(JsonObject input) => (int?)Num(input["page"]);

    // Lược đồ đầu ra: core chỉ đưa cho AI đúng những trường khai ở đây
    private static JsonObject Of(string type) => new() { ["type"] = type };
    private static JsonObject Obj(string fields) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject(fields.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(f => KeyValuePair.Create(f.Split(':')[0], (JsonNode?)Of(f.Split(':') is [_, var t] ? t : "string")))),
    };
    private static JsonObject List(JsonObject item) => new() { ["type"] = "array", ["items"] = item };
    private static JsonObject With(this JsonObject schema, string name, JsonObject value)
    {
        schema["properties"]![name] = value;
        return schema;
    }

    private static JsonObject Row() => Obj("id:integer title type locale status score:integer edit").With("issues", List(Of("string")));
    private static JsonObject Labels() => Obj(string.Join(' ', SeoAudit.Codes));
    private static JsonObject Paged(string fields) => Obj("total:integer page:integer totalPages:integer " + fields);
    private static JsonObject Id(string fields = "") => Obj("id:integer " + fields);

    private const string FindPost = """{"type":"object","properties":{"id":{"type":"integer"},"q":{"type":"string","maxLength":200}}}""";
    private const string SearchPage = """{"type":"object","properties":{"search":{"type":"string","maxLength":200},"page":{"type":"integer","minimum":1}}}""";

    /// <summary>Khung chung: thiếu quyền thì trả lời rõ, có dữ liệu thì kèm nguồn để câu trả lời dẫn được.</summary>
    internal abstract class ReadAction(string name, string right, string input, JsonObject output) : IAiAction
    {
        private readonly string _key = name.Replace('-', '_');
        public string Id => "ecomcx-seo." + name;
        public string DisplayName => Text.T($"ecomcx-seo:ai.action_{_key}_name");
        public string Description => Text.T($"ecomcx-seo:ai.action_{_key}");
        public AiRisk Risk => AiRisk.Read;
        public IReadOnlyList<string> Capabilities => [right];
        public JsonObject InputSchema => AiChanges.Schema(input);
        public JsonObject OutputSchema => ((JsonObject)output.DeepClone()).With("problem", Of("string")).With("message", Of("string"));

        public async Task<AiActionResult> RunAsync(AiActionCall call, CancellationToken ct)
        {
            if (!call.User.Can(right)) return new(Denied());
            var data = await ReadAsync(call.Input, call.User, ct);
            var rows = (data["items"] as JsonArray)?.OfType<JsonObject>() ?? [data];
            return new(data, Sources: [.. rows.Select(r => Num(r["id"])).Where(id => id is not null && right == Caps.Edit).Select(id => $"post:{id}").Take(50), $"data:seo-{name}"]);
        }

        protected abstract Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct);
    }

    private sealed class OverviewAction(IDbConnectionFactory db, IOptionStore options) : ReadAction("overview", Caps.Edit,
        """{"type":"object","properties":{"locale":{"type":"string","maxLength":10}}}""",
        Obj("totalPosts:integer truncated:boolean fixAt note notFoundUrls:integer redirects:integer")
            .With("labels", Labels()).With("counts", Obj(string.Join(' ', SeoAudit.Codes.Select(c => c + ":integer"))))
            .With("byType", List(Obj("type count:integer"))))
    {
        protected override Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct) =>
            Overview(Str(input["locale"]), db, options, user, ct);
    }

    private sealed class IssuesAction(IDbConnectionFactory db, IOptionStore options) : ReadAction("issues", Caps.Edit,
        """{"type":"object","properties":{"issue":{"type":"string","enum":[CODES]},"type":{"type":"string","maxLength":32},"locale":{"type":"string","maxLength":10},"status":{"type":"string","enum":["publish","draft","pending","private","scheduled","all"]},"search":{"type":"string","maxLength":200},"page":{"type":"integer","minimum":1}}}"""
            .Replace("CODES", string.Join(',', SeoAudit.Codes.Append("all").Select(c => $"\"{c}\""))),
        Paged("issue truncated:boolean fixAt").With("labels", Labels()).With("items", List(Row())))
    {
        protected override Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct) =>
            Issues(Str(input["issue"]), Str(input["type"]), Str(input["locale"]), Str(input["status"]), Str(input["search"]), Page(input), db, options, user, ct);
    }

    private sealed class PostDetailAction(IDbConnectionFactory db, IOptionStore options) : ReadAction("post-detail", Caps.Edit, FindPost,
        Id("title type locale status slug updatedAt edit score:integer storedScore:integer words:integer scoreNote ask")
            .With("saved", Obj("seoTitle description noindex:boolean").With("keywords", List(Of("string"))))
            .With("shown", Obj("title description approximate:boolean note"))
            .With("failed", List(Obj("id status weight:integer why")))
            .With("matches", List(Id("title"))))
    {
        protected override Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct) =>
            Post(Num(input["id"]), Str(input["q"]), db, options, user, ct);
    }

    private sealed class ConflictsAction(IDbConnectionFactory db, IOptionStore options) : ReadAction("conflicts", Caps.Edit,
        """{"type":"object","properties":{"kind":{"type":"string","enum":["keyword","title","description"]},"type":{"type":"string","maxLength":32},"locale":{"type":"string","maxLength":10},"page":{"type":"integer","minimum":1}}}""",
        Paged("kind").With("items", List(Obj("value locale count:integer").With("posts", List(Id("title score:integer path"))))))
    {
        protected override Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct) =>
            Conflicts(Str(input["kind"]), Str(input["type"]), Str(input["locale"]), Page(input), db, options, user, ct);
    }

    private sealed class LinkIdeasAction(IDbConnectionFactory db, IOptionStore options, IContentReader contents) : ReadAction("link-ideas", Caps.Edit, FindPost,
        Id("title total:integer edit ask").With("items", List(Id("title path anchor sentence"))).With("matches", List(Id("title"))))
    {
        protected override Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct) =>
            Links(Num(input["id"]), Str(input["q"]), db, options, user, contents, ct);
    }

    private sealed class NotFoundListAction(IDbConnectionFactory db) : ReadAction("404-list", Caps.Monitor404, SearchPage,
        Paged("fixAt").With("items", List(Id("uri hits:integer referer lastSeen probe:boolean"))))
    {
        protected override Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct) =>
            NotFound(Str(input["search"]), Page(input), db, ct);
    }

    private sealed class RedirectListAction(IDbConnectionFactory db, IOptionStore options) : ReadAction("redirects-list", Caps.Redirects, SearchPage,
        Paged("problemCount:integer fixAt").With("items", List(Id("comparison target type:integer status hits:integer").With("sources", List(Of("string")))))
            .With("problems", List(Id("problem meaning path"))))
    {
        protected override Task<JsonObject> ReadAsync(JsonObject input, ICurrentUser user, CancellationToken ct) =>
            RedirectList(Str(input["search"]), Page(input), db, options, ct);
    }
}
