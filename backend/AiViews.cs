using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cms.Plugin.Sdk.Ai;
using Cms.Plugin.Sdk.Localization;
using Cms.Plugin.Sdk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace EcomcxSeo;

/// <summary>
/// Việc đọc của trợ lý AI. Chỉ đọc, quyền giống nút tương ứng: bài viết theo đúng quy tắc của trang Sửa hàng loạt,
/// 404 và chuyển hướng theo quyền riêng. Tên "404-list" / "redirects-list" trùng quy ước của core để chat không thấy
/// thêm danh sách cùng nội dung do nó tự quét từ địa chỉ của màn hình.
/// </summary>
internal static partial class AiViews
{
    private const int PageSize = 30, ScanLimit = 5000, TextPrefix = 600;
    private static readonly string[] AllStatuses = ["publish", "draft", "pending", "private", "scheduled"];
    private const string BulkScreen = "/admin/ecx-seo/bulk";

    [GeneratedRegex(@"\.(php\d?|asp|aspx|env|git|sql|ini|bak|zip|tar|gz)($|/)|/(wp-|xmlrpc|phpmyadmin|\.well-known/)|/\.[a-z]", RegexOptions.IgnoreCase)]
    private static partial Regex Probe();

    // ------------------------------------------------------------------ nạp dữ liệu

    /// <summary>Điều kiện SQL "bài người này được xem và sửa" theo từng loại; null khi không loại nào được phép.</summary>
    internal static (string Sql, List<(string, object?)> Args)? Visible(ICurrentUser user, IEnumerable<string> types)
    {
        if (user.Id is not { } me) return null;
        var parts = new List<string>();
        var args = new List<(string, object?)> { ("me", me) };
        var i = 0;
        foreach (var type in types)
        {
            if (KeywordVisibility.CapabilitiesFor(type) is not { } caps || !user.Can(caps.Edit)) continue;
            args.Add(($"type{i}", type));
            parts.Add(user.Can(caps.EditOthers) ? $"type = @type{i}" : $"(type = @type{i} and author_id = @me)");
            i++;
        }
        return parts.Count == 0 ? null : ($"({string.Join(" or ", parts)})", args);
    }

    internal static string[] KnownTypes(JsonObject settings)
    {
        var listed = new[] { settings["titles"]?["postTypes"], settings["sitemap"]?["postTypes"] }
            .SelectMany(map => (map as JsonObject)?.Select(p => p.Key) ?? []);
        return ContentScope.Types(string.Join(',', new[] { "post", "page", "product" }.Concat(listed)));
    }

    private static string Columns(string text) =>
        $"id, type, title, slug, status, locale, excerpt, {text}, meta->'{SeoMeta.MetaKey}', author_id, coalesce(password, '') <> '', updated_at";

    private static SeoPost Read(System.Data.Common.DbDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        r.GetString(5), r.Str(6), r.Str(7) ?? "", r.IsDBNull(8) ? new JsonObject() : JsonNode.Parse(r.GetString(8)) as JsonObject ?? new JsonObject(),
        r.IsDBNull(9) ? null : r.GetInt64(9), r.GetBoolean(10), r.GetFieldValue<DateTimeOffset>(11));

    internal static async Task<List<SeoPost>> LoadAsync(System.Data.Common.DbConnection conn, (string Sql, List<(string, object?)> Args) visible,
        string[] statuses, string? locale, CancellationToken ct)
    {
        var sql = $"""
            select {Columns($"left(coalesce(content_text, ''), {TextPrefix})")} from posts
            where {visible.Sql} and status = any(@statuses) and (@locale = '' or locale = @locale)
            order by coalesce(published_at, created_at) desc, id desc limit {ScanLimit}
            """;
        return await Db.QueryAsync(conn, sql, Read, ct, [.. visible.Args, ("statuses", statuses), ("locale", locale ?? "")]);
    }

    private static string[] Statuses(string? status) =>
        status == "all" ? AllStatuses : status is { } s && AllStatuses.Contains(s) ? [s] : ["publish"];

    private sealed record Loaded(List<SeoPost> Posts, JsonObject Settings, Dictionary<long, Shown> Shown, string SiteName, string Tagline);

    private static async Task<Loaded?> ScanAsync(string? type, string? status, string? locale, IDbConnectionFactory db, IOptionStore options,
        ICurrentUser user, CancellationToken ct)
    {
        var settings = await SeoSettings.LoadAsync(options, ct);
        var types = string.IsNullOrWhiteSpace(type) ? KnownTypes(settings) : ContentScope.Types(type);
        if (Visible(user, types) is not { } visible) return null;
        var (name, tagline) = await SiteNamesAsync(options, ct);
        await using var conn = await db.OpenAsync(ct);
        var posts = await LoadAsync(conn, visible, Statuses(status), locale, ct);
        return new(posts, settings, posts.ToDictionary(p => p.Id, p => SeoAudit.ShownValues(p, settings, name, tagline)), name, tagline);
    }

    internal static async Task<(string Name, string Tagline)> SiteNamesAsync(IOptionStore options, CancellationToken ct) =>
        ((await options.GetAsync("site_title", ct))?.ToString() ?? "", (await options.GetAsync("site_tagline", ct))?.ToString() ?? "");

    private static JsonObject Row(SeoPost p, IEnumerable<string>? issues = null)
    {
        var row = new JsonObject
        {
            ["id"] = p.Id, ["title"] = p.Title, ["type"] = p.Type, ["locale"] = p.Locale, ["status"] = p.Status, ["score"] = p.Score,
            ["edit"] = $"/admin/posts/{p.Id}",
        };
        if (issues is not null) row["issues"] = new JsonArray([.. issues.Select(i => (JsonNode)i)]);
        return row;
    }

    private static int PageCount(int total) => Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));

    private static string Say(string key, object? args = null) => Text.Render(Text.T(key, args));
    private static JsonObject Fail(string problem, string key) => new() { ["problem"] = problem, ["message"] = Say(key) };
    private static JsonObject Denied() => Fail("denied", "ecomcx-seo:ai.denied");
    private static JsonObject Missing() => Fail("not_found", "ecomcx-seo:ai.post_not_found");
    private static JsonObject Json(object value) => (JsonObject)JsonSerializer.SerializeToNode(value, JsonSerializerOptions.Web)!;
    private static JsonObject IssueLabels() => new(SeoAudit.Codes.Select(c => KeyValuePair.Create(c, (JsonNode?)Say($"ecomcx-seo:ai.issue_{c}"))));

    // ------------------------------------------------------------------ các việc đọc

    private static async Task<JsonObject> Overview(string? locale, IDbConnectionFactory db, IOptionStore options, ICurrentUser user, CancellationToken ct)
    {
        if (await ScanAsync(null, "publish", locale, db, options, user, ct) is not { } data) return Denied();
        var issues = SeoAudit.Classify(data.Posts, data.Settings, data.Shown);
        var result = new JsonObject
        {
            ["totalPosts"] = data.Posts.Count,
            ["labels"] = IssueLabels(),
            ["truncated"] = data.Posts.Count == ScanLimit,
            ["counts"] = new JsonObject(SeoAudit.Codes.Select(c => KeyValuePair.Create(c, (JsonNode?)issues.Values.Count(v => v.Contains(c))))),
            ["byType"] = new JsonArray([.. data.Posts.GroupBy(p => p.Type).Select(g => (JsonNode)new JsonObject { ["type"] = g.Key, ["count"] = g.Count() })]),
            ["fixAt"] = BulkScreen,
            ["note"] = Say("ecomcx-seo:ai.overview_note"),
        };
        if (user.Can(Caps.Monitor404) || user.Can(Caps.Redirects))
        {
            await using var conn = await db.OpenAsync(ct);
            if (user.Can(Caps.Monitor404)) result["notFoundUrls"] = await Db.ScalarAsync<long>(conn, $"select count(*) from {Monitor404.Table}", ct);
            if (user.Can(Caps.Redirects)) result["redirects"] = await Db.ScalarAsync<long>(conn, $"select count(*) from {Redirects.Table} where status = 'active'", ct);
        }
        return result;
    }

    private static async Task<JsonObject> Issues(string? issue, string? type, string? locale, string? status, string? search, int? page,
        IDbConnectionFactory db, IOptionStore options, ICurrentUser user, CancellationToken ct)
    {
        var code = string.IsNullOrWhiteSpace(issue) ? "all" : issue.Trim();
        if (code != "all" && !SeoAudit.Codes.Contains(code)) return Fail("bad_issue", "ecomcx-seo:ai.bad_issue");
        if (await ScanAsync(type, status, locale, db, options, user, ct) is not { } data) return Denied();
        var issues = SeoAudit.Classify(data.Posts, data.Settings, data.Shown);
        var term = (search ?? "").Trim();
        var matching = data.Posts.Where(p => (code == "all" || issues[p.Id].Contains(code))
            && (term.Length == 0 || p.Title.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
        var current = Math.Clamp(page ?? 1, 1, 1000);
        return Json(new
        {
            issue = code, labels = IssueLabels(), total = matching.Count, page = current, totalPages = PageCount(matching.Count),
            truncated = data.Posts.Count == ScanLimit,
            items = matching.Skip((current - 1) * PageSize).Take(PageSize).Select(p => Row(p, issues[p.Id])),
            fixAt = code switch { "no_description" => BulkScreen + "?filter=noDescription", "no_keyword" => BulkScreen + "?filter=noKeyword", "low_score" => BulkScreen + "?filter=low", _ => BulkScreen },
        });
    }

    /// <summary>Tìm một bài theo mã hoặc một phần tiêu đề; nhiều bài khớp thì trả danh sách để hỏi lại.</summary>
    private static async Task<(JsonObject? Other, SeoPost? Post, JsonNode? Content)> FindAsync(long? id, string? q,
        System.Data.Common.DbConnection conn, JsonObject settings, ICurrentUser user, CancellationToken ct)
    {
        if (Visible(user, KnownTypes(settings)) is not { } visible) return (Denied(), null, null);
        if (id is null)
        {
            var term = (q ?? "").Trim();
            if (term.Length == 0) return (Fail("need_post", "ecomcx-seo:ai.need_post"), null, null);
            var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var matches = await Db.QueryAsync(conn, $"""
                select id, title from posts where {visible.Sql} and status = any(@statuses) and title ilike @like escape '\'
                order by (lower(title) = lower(@q)) desc, updated_at desc limit 10
                """, r => (Id: r.GetInt64(0), Title: r.GetString(1)), ct, [.. visible.Args, ("statuses", AllStatuses), ("like", like), ("q", term)]);
            if (matches.Count == 0) return (Missing(), null, null);
            if (matches.Count > 1 && !string.Equals(matches[0].Title, term, StringComparison.OrdinalIgnoreCase))
                return (Json(new { ask = Say("ecomcx-seo:ai.pick_one"), matches = matches.Select(m => new { id = m.Id, title = m.Title }) }), null, null);
            id = matches[0].Id;
        }
        var rows = await Db.QueryAsync(conn, $"""
            select {Columns("coalesce(content_text, '')")}, content::text from posts
            where id = @id and status = any(@statuses) and {visible.Sql}
            """, r => (Post: Read(r), Content: r.Str(12)), ct, [.. visible.Args, ("id", id.Value), ("statuses", AllStatuses)]);
        return rows.Count == 0 ? (Missing(), null, null)
            : (null, rows[0].Post, rows[0].Content is { } json ? JsonNode.Parse(json) : null);
    }

    private static async Task<JsonObject> Post(long? id, string? q, IDbConnectionFactory db, IOptionStore options, ICurrentUser user, CancellationToken ct)
    {
        var settings = await SeoSettings.LoadAsync(options, ct);
        await using var conn = await db.OpenAsync(ct);
        var (other, post, content) = await FindAsync(id, q, conn, settings, user, ct);
        if (post is null) return other!;
        var (name, tagline) = await SiteNamesAsync(options, ct);
        var shown = SeoAudit.ShownValues(post, settings, name, tagline);
        var usedByOther = post.Keyword.Length == 0 ? (bool?)null : await Db.ScalarAsync<long>(conn,
            $"select count(*) from posts where id <> @id and status <> 'trash' and lower(meta->'{SeoMeta.MetaKey}'->'focusKeywords'->>0) = lower(@kw)",
            ct, ("id", post.Id), ("kw", post.Keyword)) > 0;
        var score = Scoring.Analyze(new(post.Keyword, shown.Title, shown.Description, post.Slug, content,
            await IndexNow.SiteUrlAsync(options, ct), usedByOther, SeoSettings.Bool(settings["modules"]?["linkCounter"], true)));
        return Json(new
        {
            id = post.Id, title = post.Title, type = post.Type, locale = post.Locale, status = post.Status, slug = post.Slug,
            updatedAt = post.UpdatedAt, edit = $"/admin/posts/{post.Id}",
            score = score.Score, storedScore = post.Score, words = score.WordCount,
            scoreNote = Say("ecomcx-seo:ai.score_note"),
            saved = new { seoTitle = post.SeoTitle, description = post.Description, keywords = post.Keywords, noindex = SeoSettings.PostNoindex(settings, post.Type, post.Seo, post.HasPassword) },
            shown = new { title = shown.Title, description = shown.Description, approximate = shown.Approximate, note = Say("ecomcx-seo:ai.shown_note") },
            failed = score.Checks.Where(c => c.Status != "pass").OrderByDescending(c => c.Status == "fail").ThenByDescending(c => c.Weight)
                .Select(c => new { id = c.Id, status = c.Status, weight = c.Weight, why = Scoring.Why(c) }),
        });
    }

    private static async Task<JsonObject> Conflicts(string? kind, string? type, string? locale, int? page,
        IDbConnectionFactory db, IOptionStore options, ICurrentUser user, CancellationToken ct)
    {
        var what = kind is "title" or "description" ? kind : "keyword";
        if (await ScanAsync(type, "publish", locale, db, options, user, ct) is not { } data) return Denied();
        var groups = SeoAudit.Duplicates(data.Posts, what, data.Shown);
        var current = Math.Clamp(page ?? 1, 1, 1000);
        return Json(new
        {
            kind = what, total = groups.Count, page = current, totalPages = PageCount(groups.Count),
            items = groups.Skip((current - 1) * PageSize).Take(PageSize).Select(g => new
            {
                value = g.Value, locale = g.Locale, count = g.Posts.Count,
                posts = g.Posts.Take(10).Select(p => new { id = p.Id, title = p.Title, score = p.Score, path = "/" + p.Slug }),
            }),
        });
    }

    private static async Task<JsonObject> Links(long? id, string? q, IDbConnectionFactory db, IOptionStore options, ICurrentUser user,
        IContentReader contents, CancellationToken ct)
    {
        var settings = await SeoSettings.LoadAsync(options, ct);
        await using var conn = await db.OpenAsync(ct);
        var (other, post, content) = await FindAsync(id, q, conn, settings, user, ct);
        if (post is null) return other!;
        var candidates = Visible(user, KnownTypes(settings)) is { } visible ? await LoadAsync(conn, visible, ["publish"], post.Locale, ct) : [];
        // Liên kết đã có: so theo đoạn cuối của đường dẫn
        var existing = Scoring.Extract(content).Links.Select(l => RedirectMatching.Normalize(l.Href).Split('/')[^1])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var linked = candidates.Where(c => existing.Contains(c.Slug)).Select(c => c.Id).ToHashSet();
        var found = SeoAudit.LinkSuggestions(post, linked, candidates);
        var items = new JsonArray();
        foreach (var (target, anchor, sentence) in found.Take(15))
        {
            var link = (await contents.GetPostAsync(target.Id, ct))?.Link;
            items.Add(new JsonObject
            {
                ["id"] = target.Id, ["title"] = target.Title, ["path"] = string.IsNullOrEmpty(link) ? "/" + target.Slug : link,
                ["anchor"] = anchor, ["sentence"] = sentence,
            });
        }
        return Json(new { id = post.Id, title = post.Title, total = found.Count, items, edit = $"/admin/posts/{post.Id}" });
    }

    private static async Task<JsonObject> NotFound(string? search, int? page, IDbConnectionFactory db, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var current = Math.Clamp(page ?? 1, 1, 1000);
        const string where = "where (@q = '' or uri ilike @like)";
        var args = new (string, object?)[] { ("q", search ?? ""), ("like", $"%{search}%") };
        var total = await Db.ScalarAsync<long>(conn, $"select count(*) from {Monitor404.Table} {where}", ct, args);
        var items = await Db.QueryAsync(conn,
            $"select id, uri, hits, referer, last_seen from {Monitor404.Table} {where} order by hits desc, last_seen desc limit {PageSize} offset @o",
            r => new { id = r.GetInt64(0), uri = r.GetString(1), hits = r.GetInt64(2), referer = r.Str(3), lastSeen = r.GetFieldValue<DateTimeOffset>(4), probe = Probe().IsMatch(r.GetString(1)) },
            ct, [.. args, ("o", (current - 1) * PageSize)]);
        return Json(new { total, page = current, totalPages = PageCount((int)total), items, fixAt = "/admin/ecx-seo/404" });
    }

    private static async Task<JsonObject> RedirectList(string? search, int? page, IDbConnectionFactory db, IOptionStore options, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var rows = await Redirects.ReadRowsAsync(conn, ct);
        var term = (search ?? "").Trim();
        var matching = rows.Where(r => term.Length == 0 || r.Target.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.Sources.Any(s => s.Pattern.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.UpdatedAt).ThenBy(r => r.Id).ToList();
        var problems = RedirectProblems(rows, await Redirects.SiteAsync(options, ct));
        var current = Math.Clamp(page ?? 1, 1, 1000);
        return Json(new
        {
            total = matching.Count, page = current, totalPages = PageCount(matching.Count),
            items = matching.Skip((current - 1) * PageSize).Take(PageSize).Select(r => new
            {
                id = r.Id, sources = r.Sources.Take(5).Select(s => s.Pattern), comparison = r.Sources.FirstOrDefault()?.Comparison,
                target = r.Target, type = r.Type, status = r.Status, hits = r.Hits,
            }),
            problemCount = problems.Count,
            problems = problems.Take(30).Select(p => new { id = p.Id, problem = p.Problem, meaning = Say($"ecomcx-seo:ai.redirect_{p.Problem}"), path = p.Path }),
            fixAt = "/admin/ecx-seo/redirects",
        });
    }

    /// <summary>Vòng lặp (đi mãi không tới đích) và chuỗi (đích lại bị chuyển tiếp), theo các nguồn khớp chính xác đang bật.</summary>
    internal static List<(long Id, string Problem, string Path)> RedirectProblems(IReadOnlyList<RedirectRow> rows, Uri? site)
    {
        var active = rows.Where(r => r.Status == "active").ToList();
        var next = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in active)
            foreach (var source in row.Sources.Where(s => s.Comparison == "exact"))
                next.TryAdd(source.Pattern, Local(row.Target, site));
        var problems = new List<(long, string, string)>();
        foreach (var row in active)
            foreach (var source in row.Sources.Where(s => s.Comparison == "exact"))
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { source.Pattern };
                var at = Local(row.Target, site);
                var steps = 1;
                while (at is not null && next.TryGetValue(at, out var onward))
                {
                    if (!seen.Add(at)) { steps = -1; break; }
                    at = onward;
                    steps++;
                }
                if (steps == -1 || (at is not null && seen.Contains(at))) problems.Add((row.Id, "loop", source.Pattern));
                else if (steps > 1) problems.Add((row.Id, "chain", source.Pattern));
            }
        return problems;
    }

    private static string? Local(string target, Uri? site) =>
        target.StartsWith('/') || (site is not null && RedirectMatching.WebUri(target) is { } url && RedirectMatching.SameOrigin(site, url))
            ? RedirectMatching.Normalize(target) : null;
}
