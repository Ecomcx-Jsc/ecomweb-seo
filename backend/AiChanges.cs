using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cms.Plugin.Sdk.Ai;
using Cms.Plugin.Sdk.Contracts;
using Cms.Plugin.Sdk.Hooks;
using Cms.Plugin.Sdk.Localization;
using Cms.Plugin.Sdk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace EcomcxSeo;

/// <summary>
/// Việc đề xuất của AI: đổi ô SEO, chuyển hướng, mẫu tiêu đề. Việc chỉ trả mục chờ duyệt; ghi là việc của loại thay đổi
/// khi người dùng bấm áp dụng, và hoàn tác được.
/// </summary>
internal static class AiChanges
{
    public static void AddTo(IServiceCollection services)
    {
        services.AddScoped<IAiAction, SeoEditAction>();
        services.AddScoped<IAiAction, RedirectEditAction>();
        services.AddScoped<IAiAction, TitleTemplateAction>();
        services.AddScoped<IAiChangeKind, PostSeoKind>();
        services.AddScoped<IAiChangeKind, RedirectKind>();
        services.AddScoped<IAiChangeKind, TitleTemplateKind>();
    }

    public const int MaxItems = 200;

    internal static JsonObject Schema(string json) => (JsonObject)JsonNode.Parse(json)!;
    internal static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null;
    internal static long? Number(JsonNode? n) => long.TryParse(n?.ToString(), out var l) ? l : null;
    internal static bool? Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    /// <summary>Chữ trả cho AI đọc: dịch ngay theo ngôn ngữ người hỏi.</summary>
    internal static string Say(string token) => Cms.Plugin.Sdk.Localization.Text.Render(token);

    internal static AiActionResult Result(List<AiChangeItem> changes, JsonArray rejected, JsonArray skipped, JsonArray? warnings = null) =>
        new(new JsonObject
        {
            ["proposed"] = changes.Count, ["rejected"] = rejected, ["skipped"] = skipped, ["warnings"] = warnings ?? new JsonArray(),
            ["note"] = Say(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.nothing_written")),
        }, changes.Count > 0 ? changes : null);

    private const string Row = """{"type":"array","items":{"type":"object","properties":{"postId":{"type":"integer"},"item":{"type":"integer"},"field":{"type":"string"},"why":{"type":"string"}}}}""";
    internal static JsonObject WriteOutput => Schema("""
        {"type":"object","properties":{"proposed":{"type":"integer"},"note":{"type":"string"},"rejected":ROW,"skipped":ROW,"warnings":ROW,
          "current":{"type":"object","properties":{"title":{"type":"string"},"description":{"type":"string"}}}}}
        """.Replace("ROW", Row));
}

/// <summary>ecomcx-seo.seo-edit: tiêu đề, mô tả, từ khoá, noindex cho một hoặc nhiều bài.</summary>
internal sealed partial class SeoEditAction(IDbConnectionFactory db) : IAiAction
{
    public const int TitleMin = 15, TitleMax = 65, DescriptionMin = 70, DescriptionMax = 160, KeywordMax = 60, Keywords = 5;

    public string Id => "ecomcx-seo.seo-edit";
    public string DisplayName => Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.action_seo_edit_name");
    public string Description => Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.action_seo_edit",
        new { titleMin = TitleMin, titleMax = TitleMax, descriptionMin = DescriptionMin, descriptionMax = DescriptionMax, keywords = Keywords });
    public AiRisk Risk => AiRisk.Write;
    public IReadOnlyList<string> Capabilities => [Caps.Edit];
    public JsonObject InputSchema => AiChanges.Schema("""
        {"type":"object","required":["items"],"properties":{
          "items":{"type":"array","maxItems":MAX,"items":{"type":"object","required":["postId"],"properties":{
            "postId":{"type":"integer"},"title":{"type":"string"},"description":{"type":"string"},
            "keywords":{"type":"array","items":{"type":"string"}},"noindex":{"type":"boolean"}}}},
          "overwrite":{"type":"boolean"}}}
        """.Replace("MAX", AiChanges.MaxItems.ToString()));
    public JsonObject OutputSchema => AiChanges.WriteOutput;

    [GeneratedRegex(@"[<>\r\n]")] private static partial Regex Markup();

    public async Task<AiActionResult> RunAsync(AiActionCall call, CancellationToken ct)
    {
        var items = (call.Input["items"] as JsonArray ?? []).OfType<JsonObject>().Take(AiChanges.MaxItems).ToList();
        var overwrite = AiChanges.Flag(call.Input["overwrite"]) == true;
        var ids = items.Select(i => AiChanges.Number(i["postId"]) ?? 0).ToArray();
        var changes = new List<AiChangeItem>();
        JsonArray rejected = [], skipped = [], warnings = [];
        void Reject(long id, string why) => rejected.Add((JsonNode)new JsonObject { ["postId"] = id, ["why"] = AiChanges.Say(why) });

        await using var conn = await db.OpenAsync(ct);
        var posts = (await Db.QueryAsync(conn,
                $"select id, type, locale, title, author_id, meta->'{SeoMeta.MetaKey}' from posts where id = any(@ids) and status <> 'trash'",
                r => (Id: r.GetInt64(0), Type: r.GetString(1), Locale: r.GetString(2), Title: r.GetString(3),
                    Author: r.IsDBNull(4) ? (long?)null : r.GetInt64(4),
                    Seo: r.IsDBNull(5) ? new JsonObject() : JsonNode.Parse(r.GetString(5)) as JsonObject ?? new JsonObject()), ct, ("ids", ids)))
            .ToDictionary(p => p.Id);
        // Chữ đã dùng trong chính lô này (ngôn ngữ + ô + nội dung)
        var used = new HashSet<string>(StringComparer.Ordinal);
        var done = new HashSet<long>();

        foreach (var item in items)
        {
            var id = AiChanges.Number(item["postId"]) ?? 0;
            if (!posts.TryGetValue(id, out var post) || !PostSeoKind.MayEdit(call.User, post.Type, post.Id, post.Author))
            {
                Reject(id, Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.post_not_editable"));
                continue;
            }
            if (!done.Add(id)) { Reject(id, Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.post_repeated")); continue; }
            var after = new JsonObject();
            var errors = new List<string>();
            var keyword = SeoSettings.Strings(post.Seo["focusKeywords"]).FirstOrDefault() ?? "";

            if (item["keywords"] is JsonArray list)
            {
                var words = list.Select(k => AiChanges.Text(k) ?? "").Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (!overwrite && keyword.Length > 0) Skip(id, "keywords");
                else if (words.Count is 0 or > Keywords || words.Any(w => w.Length > KeywordMax || Markup().IsMatch(w)))
                    errors.Add(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.keywords_limit", new { count = Keywords, max = KeywordMax }));
                else if (await TakenAsync("focusKeywords->>0", words[0])) errors.Add(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.keyword_taken", new { keyword = words[0] }));
                else { after["focusKeywords"] = new JsonArray([.. words.Select(w => (JsonNode)w)]); keyword = words[0]; }
            }
            await TextField("title", TitleMin, TitleMax);
            await TextField("description", DescriptionMin, DescriptionMax);
            if (AiChanges.Flag(item["noindex"]) is { } noindex && AiChanges.Flag(post.Seo["robots"]?["noindex"]) != noindex) after["noindex"] = noindex;

            if (errors.Count > 0) { Reject(id, string.Join("; ", errors)); continue; }
            if (after.Count > 0) changes.Add(new("ecomcx-seo/post-seo", id.ToString(), null, after));

            void Skip(long postId, string field) => skipped.Add((JsonNode)new JsonObject
            {
                ["postId"] = postId, ["field"] = AiChanges.Say(Cms.Plugin.Sdk.Localization.Text.T($"ecomcx-seo:ai.field_{field}")),
                ["why"] = AiChanges.Say(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.already_set")),
            });

            async Task TextField(string field, int min, int max)
            {
                var name = Cms.Plugin.Sdk.Localization.Text.T($"ecomcx-seo:ai.field_{field}");
                if (AiChanges.Text(item[field]) is not { Length: > 0 } value) return;
                if (!overwrite && SeoSettings.Str(post.Seo[field]).Trim().Length > 0) { Skip(id, field); return; }
                if (value.Length < min || value.Length > max) errors.Add(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.bad_length", new { name, length = value.Length, min, max }));
                else if (Markup().IsMatch(value)) errors.Add(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.no_markup", new { name }));
                else if (await TakenAsync(field, value)) errors.Add(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.text_taken", new { name }));
                else
                {
                    after[field] = value;
                    if (keyword.Length > 0 && !Scoring.Fold(value).Contains(Scoring.Fold(keyword), StringComparison.Ordinal))
                        warnings.Add((JsonNode)new JsonObject { ["postId"] = id, ["why"] = AiChanges.Say(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.keyword_missing", new { name, keyword })) });
                }
            }

            async Task<bool> TakenAsync(string path, string value)
            {
                var key = $"{post.Locale}\u0001{path}\u0001{value.ToLowerInvariant()}";
                if (!used.Add(key)) return true;
                var expression = path == "focusKeywords->>0" ? "->'focusKeywords'->>0" : $"->>'{path}'";
                return await Db.ScalarAsync<long>(conn,
                    $"select count(*) from posts where id <> @id and locale = @locale and status <> 'trash' and lower(meta->'{SeoMeta.MetaKey}'{expression}) = lower(@v)",
                    ct, ("id", id), ("locale", post.Locale), ("v", value)) > 0;
            }
        }
        return AiChanges.Result(changes, rejected, skipped, warnings);
    }
}

/// <summary>ecomcx-seo/post-seo: chỉ đụng các ô có trong đề xuất; phần còn lại của _ecx_seo giữ nguyên.</summary>
internal sealed class PostSeoKind(IContentWriter content) : IAiChangeKind
{
    private static readonly string[] Fields = ["title", "description", "focusKeywords", "noindex"];
    public string Kind => "ecomcx-seo/post-seo";

    internal static bool MayEdit(ICurrentUser user, string type, long id, long? author) =>
        user.Can(Caps.Edit) && KeywordVisibility.CapabilitiesFor(type) is { } caps && user.Id is { } me
        && user.Can(caps.Edit, "post", id) && (author == me || user.Can(caps.EditOthers, "post", id));

    public bool Permits(AiChangeItem item, ICurrentUser user) => user.Can(Caps.Edit);

    public JsonNode Validate(string target, JsonNode? after)
    {
        if (!long.TryParse(target, out _) || after is not JsonObject o || o.Count == 0 || o.Any(p => !Fields.Contains(p.Key)))
            throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.invalid_proposal"));
        return o.DeepClone();
    }

    private async Task<PostDto> LoadAsync(string target, ICurrentUser user, CancellationToken ct)
    {
        var post = long.TryParse(target, out var id) ? await content.GetPostAsync(id, ct) : null;
        if (post is null) throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.post_gone"));
        if (!MayEdit(user, post.Type, post.Id, post.AuthorId)) throw new AiChangeForbiddenException();
        return post;
    }

    private static JsonObject Current(JsonObject seo, JsonObject after) => new(after.Select(p => KeyValuePair.Create(p.Key,
        (p.Key == "noindex" ? seo["robots"]?["noindex"] : seo[p.Key])?.DeepClone())));

    public async Task<(JsonNode Before, string Label)> ReadAsync(string target, JsonNode after, ICurrentUser user, CancellationToken ct)
    {
        var post = await LoadAsync(target, user, ct);
        return (Current(post.Meta[SeoMeta.MetaKey] as JsonObject ?? new JsonObject(), after.AsObject()), post.Title);
    }

    public Task<JsonNode> ApplyAsync(AiChangeItem item, ICurrentUser user, CancellationToken ct) => WriteAsync(item.Target, item.After!.AsObject(), user, ct);

    public async Task RevertAsync(AiChangeItem item, ICurrentUser user, CancellationToken ct) =>
        await WriteAsync(item.Target, item.Before!.AsObject(), user, ct);

    /// <summary>Ghi các ô (null = bỏ ô) và trả giá trị cũ của đúng các ô đó.</summary>
    private async Task<JsonNode> WriteAsync(string target, JsonObject values, ICurrentUser user, CancellationToken ct)
    {
        var post = await LoadAsync(target, user, ct);
        var seo = (post.Meta[SeoMeta.MetaKey]?.DeepClone() as JsonObject) ?? new JsonObject();
        var before = Current(seo, values);
        foreach (var (key, value) in values)
        {
            var owner = seo;
            if (key == "noindex") owner = seo["robots"] as JsonObject ?? (JsonObject)(seo["robots"] = new JsonObject());
            if (value is null) owner.Remove(key); else owner[key] = value.DeepClone();
        }
        await content.UpdatePostAsync(post.Id, new PostWrite { Meta = new JsonObject { [SeoMeta.MetaKey] = seo } }, ct);
        return before;
    }
}

/// <summary>ecomcx-seo.redirect-edit: tạo, sửa, tắt chuyển hướng (gồm chuyển đường dẫn 404).</summary>
internal sealed class RedirectEditAction(IDbConnectionFactory db, IOptionStore options) : IAiAction
{
    public string Id => "ecomcx-seo.redirect-edit";
    public string DisplayName => Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.action_redirect_edit_name");
    public string Description => Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.action_redirect_edit");
    public AiRisk Risk => AiRisk.Write;
    public IReadOnlyList<string> Capabilities => [Caps.Redirects];
    public JsonObject InputSchema => AiChanges.Schema("""
        {"type":"object","required":["items"],"properties":{"items":{"type":"array","maxItems":MAX,"items":{"type":"object","properties":{
          "id":{"type":"integer"},"sources":{"type":"array","items":{"type":"string"}},"target":{"type":"string"},
          "type":{"type":"integer","enum":[301,302,307,308,410,451]},"status":{"type":"string","enum":["active","inactive"]}}}}}}
        """.Replace("MAX", AiChanges.MaxItems.ToString()));
    public JsonObject OutputSchema => AiChanges.WriteOutput;

    public async Task<AiActionResult> RunAsync(AiActionCall call, CancellationToken ct)
    {
        var items = (call.Input["items"] as JsonArray ?? []).OfType<JsonObject>().Take(AiChanges.MaxItems).ToList();
        var changes = new List<AiChangeItem>();
        JsonArray rejected = [];
        void Reject(int index, string why) => rejected.Add((JsonNode)new JsonObject { ["item"] = index + 1, ["why"] = AiChanges.Say(why) });
        if (!call.User.Can(Caps.Redirects))
        {
            Reject(0, Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.denied"));
            return AiChanges.Result(changes, rejected, []);
        }
        var site = await Redirects.SiteAsync(options, ct);
        await using var conn = await db.OpenAsync(ct);
        var rows = await Redirects.ReadRowsAsync(conn, ct);
        var rules = Redirects.ActiveRules(rows);
        var next = long.MaxValue - items.Count - 1;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var id = AiChanges.Number(item["id"]);
            var old = id is null ? null : rows.FirstOrDefault(r => r.Id == id);
            if (id is not null && old is null) { Reject(i, Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.rule_gone")); continue; }
            var sources = item["sources"] is JsonArray a
                ? a.Select(x => AiChanges.Text(x) ?? "").Where(x => x.Length > 0).Select(x => new RedirectSource(Redirects.Normalize(x))).ToList()
                : old?.Sources ?? [];
            var input = new RedirectInput(sources, AiChanges.Text(item["target"]) ?? old?.Target, (int)(AiChanges.Number(item["type"]) ?? old?.Type ?? 301),
                AiChanges.Text(item["status"]) ?? old?.Status ?? "active", old?.Notes);
            if (old is null && sources.Any(s => rows.Any(r => r.Status == "active" && r.Sources.Any(o => string.Equals(o.Pattern, s.Pattern, StringComparison.OrdinalIgnoreCase)))))
            {
                Reject(i, Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.source_has_rule"));
                continue;
            }
            var ruleId = old?.Id ?? ++next;
            rules.RemoveAll(r => r.Id == ruleId);
            if (Redirects.Validate(input, rules, site, ruleId) is not null)
            {
                Reject(i, Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.redirect_invalid"));
                continue;
            }
            if (input.Status == "active") rules.Add(Redirects.ToRule(ruleId, input));
            changes.Add(new("ecomcx-seo/redirect", old is null ? $"new-{i + 1}" : old.Id.ToString(), null, RedirectKind.Json(input)));
        }
        return AiChanges.Result(changes, rejected, []);
    }
}

/// <summary>ecomcx-seo/redirect: đích "new-n" là tạo mới (hoàn tác = xoá quy tắc vừa tạo), số là sửa quy tắc đó.</summary>
internal sealed class RedirectKind(IDbConnectionFactory db, IOptionStore options, IHookBus hooks) : IAiChangeKind
{
    public string Kind => "ecomcx-seo/redirect";
    public bool Permits(AiChangeItem item, ICurrentUser user) => user.Can(Caps.Redirects);

    internal static JsonObject Json(RedirectInput input) => new()
    {
        ["sources"] = new JsonArray([.. input.Sources.Select(s => (JsonNode)new JsonObject { ["pattern"] = s.Pattern, ["comparison"] = s.Comparison, ["ignoreCase"] = s.IgnoreCase })]),
        ["target"] = input.Target ?? "", ["type"] = input.Type, ["status"] = input.Status,
    };

    private static RedirectInput Input(JsonNode? node)
    {
        if (node is not JsonObject o || o["sources"] is not JsonArray sources) throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.invalid_proposal"));
        return new(sources.Select(s => new RedirectSource(AiChanges.Text(s?["pattern"]) ?? "", AiChanges.Text(s?["comparison"]) ?? "exact",
                AiChanges.Flag(s?["ignoreCase"]) ?? true)).ToList(),
            AiChanges.Text(o["target"]), (int)(AiChanges.Number(o["type"]) ?? 301), AiChanges.Text(o["status"]) ?? "active");
    }

    private static bool IsNew(string target) => target.StartsWith("new-", StringComparison.Ordinal);

    public JsonNode Validate(string target, JsonNode? after)
    {
        if (!IsNew(target) && !long.TryParse(target, out _)) throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.invalid_proposal"));
        return Json(Input(after));
    }

    public async Task<(JsonNode Before, string Label)> ReadAsync(string target, JsonNode after, ICurrentUser user, CancellationToken ct)
    {
        if (!user.Can(Caps.Redirects)) throw new AiChangeForbiddenException();
        var input = Input(after);
        var label = $"{input.Sources.FirstOrDefault()?.Pattern} → {input.Target}";
        if (IsNew(target)) return (new JsonObject(), label);
        await using var conn = await db.OpenAsync(ct);
        var row = (await Redirects.ReadRowsAsync(conn, ct)).FirstOrDefault(r => r.Id.ToString() == target)
            ?? throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.rule_gone"));
        return (Json(new(row.Sources, row.Target, row.Type, row.Status)), label);
    }

    public async Task<JsonNode> ApplyAsync(AiChangeItem item, ICurrentUser user, CancellationToken ct)
    {
        if (!user.Can(Caps.Redirects)) throw new AiChangeForbiddenException();
        return await SaveAsync(item.Target, Input(item.After), ct);
    }

    public async Task RevertAsync(AiChangeItem item, ICurrentUser user, CancellationToken ct)
    {
        if (!user.Can(Caps.Redirects)) throw new AiChangeForbiddenException();
        if (AiChanges.Number(item.Before?["createdId"]) is not { } created) { await SaveAsync(item.Target, Input(item.Before), ct); return; }
        await using var conn = await db.OpenAsync(ct);
        await Db.ExecAsync(conn, $"delete from {Redirects.Table} where id = @id", ct, ("id", created));
        await Redirects.ChangedAsync(hooks, ct);
    }

    private async Task<JsonNode> SaveAsync(string target, RedirectInput input, CancellationToken ct)
    {
        var site = await Redirects.SiteAsync(options, ct);
        await using var conn = await db.OpenAsync(ct);
        await using var tx = await Redirects.BeginWriteAsync(conn, ct);
        var rows = await Redirects.ReadRowsAsync(conn, ct);
        var id = IsNew(target) ? long.MaxValue : long.Parse(target);
        if (Redirects.Validate(input, Redirects.ActiveRules(rows), site, id) is not null)
            throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.redirect_invalid"));
        JsonObject before;
        if (IsNew(target)) before = new() { ["createdId"] = await Redirects.InsertAsync(conn, input, ct) };
        else
        {
            var row = rows.FirstOrDefault(r => r.Id == id) ?? throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.rule_gone"));
            before = Json(new(row.Sources, row.Target, row.Type, row.Status));
            await Db.ExecAsync(conn, $"update {Redirects.Table} set sources = @s::jsonb, target = @t, type = @ty, status = @st, updated_at = now() where id = @id", ct,
                ("s", System.Text.Json.JsonSerializer.Serialize(input.Sources, SeoSettings.Json)),
                ("t", input.Type is 410 or 451 ? "" : input.Target ?? ""), ("ty", input.Type), ("st", input.Status), ("id", id));
        }
        await tx.CommitAsync(ct);
        await Redirects.ChangedAsync(hooks, ct);
        return before;
    }
}

/// <summary>ecomcx-seo.title-template: mẫu tiêu đề / mô tả theo loại nội dung.</summary>
internal sealed partial class TitleTemplateAction(IOptionStore options) : IAiAction
{
    [GeneratedRegex("^[a-z][a-z0-9_-]{0,31}$")] private static partial Regex TypeName();
    [GeneratedRegex(@"%([a-z0-9_]+)%", RegexOptions.IgnoreCase)] private static partial Regex Variable();
    private static readonly string[] Known = ["title", "sitename", "sitedesc", "sep", "excerpt", "category", "categories", "tags", "tag",
        "date", "modified", "currentyear", "currentmonth", "currentdate", "page", "id", "name", "post_type"];

    public string Id => "ecomcx-seo.title-template";
    public string DisplayName => Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.action_title_template_name");
    public string Description => Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.action_title_template");
    public AiRisk Risk => AiRisk.Write;
    public IReadOnlyList<string> Capabilities => [Caps.Settings];
    public JsonObject InputSchema => AiChanges.Schema("""
        {"type":"object","required":["type"],"properties":{"type":{"type":"string"},"title":{"type":"string"},"description":{"type":"string"}}}
        """);
    public JsonObject OutputSchema => AiChanges.WriteOutput;

    internal static string? Problem(string type, JsonObject values)
    {
        if (!TypeName().IsMatch(type)) return Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.bad_type");
        foreach (var (field, node) in values)
        {
            var value = AiChanges.Text(node) ?? "";
            if (value.Length > 200) return Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.template_too_long");
            if (Variable().Matches(value).Any(m => !Known.Contains(m.Groups[1].Value.ToLowerInvariant()))) return Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.unknown_variable");
            if (field == "title" && value.Length > 0 && !value.Contains("%title%", StringComparison.OrdinalIgnoreCase))
                return Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.template_needs_title");
        }
        return null;
    }

    public async Task<AiActionResult> RunAsync(AiActionCall call, CancellationToken ct)
    {
        var type = AiChanges.Text(call.Input["type"]) ?? "";
        var values = new JsonObject();
        foreach (var field in new[] { "title", "description" })
            if (AiChanges.Text(call.Input[field]) is { Length: > 0 } v) values[field] = v;
        var problem = !call.User.Can(Caps.Settings) ? Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.denied")
            : values.Count == 0 ? Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.no_template") : Problem(type, values);
        if (problem is not null) return AiChanges.Result([], [(JsonNode)new JsonObject { ["why"] = AiChanges.Say(problem) }], []);
        var current = (await SeoSettings.LoadAsync(options, ct))["titles"]?["postTypes"]?[type];
        var result = AiChanges.Result([new("ecomcx-seo/title-template", type, null, values)], [], []);
        if (current is JsonObject now)
            result.Data!["current"] = new JsonObject { ["title"] = SeoSettings.Str(now["title"]), ["description"] = SeoSettings.Str(now["description"]) };
        return result;
    }
}

/// <summary>ecomcx-seo/title-template: đích là tên loại nội dung.</summary>
internal sealed class TitleTemplateKind(IOptionStore options, IDbConnectionFactory db, IHookBus hooks) : IAiChangeKind
{
    public string Kind => "ecomcx-seo/title-template";
    public bool Permits(AiChangeItem item, ICurrentUser user) => user.Can(Caps.Settings);

    public JsonNode Validate(string target, JsonNode? after)
    {
        if (after is not JsonObject o || o.Count == 0 || o.Any(p => p.Key is not ("title" or "description"))
            || TitleTemplateAction.Problem(target, o) is not null)
            throw new AiChangeRejectedException(Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.invalid_proposal"));
        return o.DeepClone();
    }

    private static JsonObject Current(JsonObject settings, string type, JsonObject after) => new(after.Select(p =>
        KeyValuePair.Create(p.Key, (JsonNode?)SeoSettings.Str(settings["titles"]?["postTypes"]?[type]?[p.Key]))));

    public async Task<(JsonNode Before, string Label)> ReadAsync(string target, JsonNode after, ICurrentUser user, CancellationToken ct)
    {
        if (!user.Can(Caps.Settings)) throw new AiChangeForbiddenException();
        return (Current(await SeoSettings.LoadAsync(options, ct), target, after.AsObject()), Cms.Plugin.Sdk.Localization.Text.T("ecomcx-seo:ai.template_label", new { type = target }));
    }

    public async Task<JsonNode> ApplyAsync(AiChangeItem item, ICurrentUser user, CancellationToken ct)
    {
        if (!user.Can(Caps.Settings)) throw new AiChangeForbiddenException();
        var before = Current(await SeoSettings.LoadAsync(options, ct), item.Target, item.After!.AsObject());
        await SaveAsync(item.Target, item.After!.AsObject(), ct);
        return before;
    }

    public async Task RevertAsync(AiChangeItem item, ICurrentUser user, CancellationToken ct)
    {
        if (!user.Can(Caps.Settings)) throw new AiChangeForbiddenException();
        await SaveAsync(item.Target, item.Before!.AsObject(), ct);
    }

    private async Task SaveAsync(string type, JsonObject values, CancellationToken ct)
    {
        var patch = new JsonObject { ["titles"] = new JsonObject { ["postTypes"] = new JsonObject { [type] = values.DeepClone() } } };
        await SeoSettings.SaveAsync(options, db, patch, null, ct);
        await hooks.DoAsync(HookNames.ContentChanged, new ContentChangedEvent(["site", "posts"]), ct);
    }
}
