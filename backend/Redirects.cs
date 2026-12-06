using System.Data.Common;
using System.Text;
using System.Text.Json;
using Cms.Plugin.Sdk;
using Cms.Plugin.Sdk.Contracts;
using Cms.Plugin.Sdk.Hooks;
using Cms.Plugin.Sdk.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Cms.Plugin.Sdk.Localization;
namespace EcomcxSeo;

public sealed record RedirectSource(string Pattern, string Comparison = "exact", bool IgnoreCase = true);
public sealed record RedirectInput(List<RedirectSource> Sources, string? Target, int Type = 301, string Status = "active", string? Notes = null);
public sealed record RedirectRow(long Id, List<RedirectSource> Sources, string Target, int Type, string Status, long Hits, bool IsAuto, string? Notes,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? LastAccessedAt);
public sealed record BulkInput(string Action, List<long> Ids);
public sealed record PathInput(string Path);
public sealed record ImportInput(string? Csv, bool DryRun = false);

/// <summary>
/// Chuyển hướng: mỗi quy tắc có nhiều nguồn (khớp chính xác / chứa / bắt đầu / kết thúc / regex), đích, mã 301/302/307/410/451.
/// Quy tắc đang bật được giữ trong bộ nhớ (làm mới khi sửa và mỗi 30 giây) → không truy vấn DB cho mỗi lượt xem trang.
/// </summary>
public static class Redirects
{
    public const string Table = "ecx_seo_redirects";
    public static readonly int[] Types = [301, 302, 307, 308, 410, 451];
    /// <summary>410/451 không chuyển đi đâu: trang trả "không tìm thấy" (Next.js chưa hỗ trợ mã 410 cho trang).</summary>
    public const string GonePath = "/__ecx-seo-gone__";

    // The host that exposes GoneStatusCode also emits exact redirect codes at the website edge.
    private static readonly System.Reflection.PropertyInfo? GoneStatusCode = typeof(ResolveRequest).GetProperty("GoneStatusCode");
    internal static Dictionary<int, int> StatusCodes() => Types.ToDictionary(type => type, EffectiveStatus);
    private static int EffectiveStatus(int configured) => EffectiveStatus(configured, GoneStatusCode is not null);
    internal static int EffectiveStatus(int configured, bool exact) => exact ? configured : configured switch
    {
        301 => 308,
        302 => 307,
        410 or 451 => 404,
        _ => configured,
    };

    internal static void SetTerminalStatus(ResolveRequest request, int status)
    {
        if (GoneStatusCode is null) request.Path = GonePath;
        else GoneStatusCode.SetValue(request, status);
    }

    private static volatile RuleIndex? _rules;
    private static DateTimeOffset _loadedAt;
    private static readonly SemaphoreSlim LoadLock = new(1, 1);
    public static void Invalidate() => _rules = null;

    /// <summary>Quy tắc đổi → bỏ bộ nhớ đệm ở API và báo website làm mới kết quả phân giải đường dẫn (cache theo tag "posts").</summary>
    public static Task ChangedAsync(IHookBus hooks, CancellationToken ct)
    {
        Invalidate();
        return hooks.DoAsync(HookNames.ContentChanged, new ContentChangedEvent(["posts"]), ct);
    }

    public static void Register(IPluginContext ctx)
    {
        ctx.Migrations.Add("001_redirects", $"""
            create table if not exists {Table} (
                id bigserial primary key,
                sources jsonb not null default '[]',
                target text not null default '',
                type int not null default 301,
                status text not null default 'active',
                hits bigint not null default 0,
                is_auto boolean not null default false,
                notes text,
                created_at timestamptz not null default now(),
                updated_at timestamptz not null default now(),
                last_accessed_at timestamptz
            );
            create index if not exists ix_{Table}_status on {Table} (status);
            """, $"drop table if exists {Table}");

        // Chạy trước khi CMS phân giải URL
        ctx.Filters.Add<ResolveRequest>(FilterNames.ResolveRequest, async (req, h) =>
        {
            var s = await SeoSettings.LoadAsync(h.Services.GetRequiredService<IOptionStore>(), h.CancellationToken);
            if (!SeoSettings.Bool(s["modules"]?["redirections"], true)) return req;
            var db = h.Services.GetRequiredService<IDbConnectionFactory>();
            var site = await SiteAsync(h.Services.GetRequiredService<IOptionStore>(), h.CancellationToken);
            var match = RedirectMatching.Resolve(await RulesAsync(db, h.CancellationToken), req.Path, site);
            if (match is null) return req;
            var (rule, target) = match.Value;
            _ = CountHitAsync(db, rule.Id);
            if (rule.Gone)
            {
                SetTerminalStatus(req, rule.Type);
                return req;
            }
            if (SeoSettings.Bool(s["redirections"]?["keepQuery"], true))
                target = RedirectMatching.KeepQuery(target, req.Query);
            req.Redirect = new RedirectResult(target, rule.Type);
            return req;
        }, priority: 1);

        // Đổi đường dẫn bài đã đăng → tự tạo chuyển hướng 301 từ link cũ
        ctx.Hooks.On<PostEvent>(HookNames.PostSaved, async (e, h) =>
        {
            if (e.Previous is null || e.Previous.Status != "publish" || e.Post.Status != "publish") return;
            if (e.Previous.Link == e.Post.Link || Normalize(e.Previous.Link) == "/") return;
            var s = await SeoSettings.LoadAsync(h.Services.GetRequiredService<IOptionStore>(), h.CancellationToken);
            if (!SeoSettings.Bool(s["modules"]?["redirections"], true) || !SeoSettings.Bool(s["redirections"]?["autoOnSlugChange"], true)) return;
            var db = h.Services.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await db.OpenAsync(h.CancellationToken);
            var oldPath = Normalize(e.Previous.Link);
            var newPath = Normalize(e.Post.Link);
            var site = await SiteAsync(h.Services.GetRequiredService<IOptionStore>(), h.CancellationToken);
            await using var tx = await BeginWriteAsync(conn, h.CancellationToken);
            await Db.ExecAsync(conn, $"delete from {Table} where is_auto and sources @> @src::jsonb", h.CancellationToken,
                ("src", JsonSerializer.Serialize(new[] { new { pattern = newPath } })));
            var rows = await ReadRowsAsync(conn, h.CancellationToken);
            var rules = ActiveRules(rows);
            if (RedirectMatching.IsTarget(newPath))
            {
                foreach (var row in rows.Where(r => r.IsAuto && r.Target == oldPath))
                {
                    var rule = RedirectMatching.Compile(row.Id, row.Sources, newPath, row.Type);
                    if (RedirectMatching.WouldLoop(rule, rules, site)) continue;
                    await Db.ExecAsync(conn, $"update {Table} set target = @t, updated_at = now() where id = @id", h.CancellationToken,
                        ("t", newPath), ("id", row.Id));
                    rules.RemoveAll(r => r.Id == row.Id);
                    if (row.Status == "active") rules.Add(rule);
                }
                if (!rows.Any(r => r.Sources.Any(src => src.Pattern == oldPath)))
                {
                    var input = new RedirectInput([new RedirectSource(oldPath)], newPath, Notes: Text.T("ecomcx-seo:redirects.created_automatically_when_post_s", new { id = e.Post.Id }));
                    if (Validate(input, rules, site) is null)
                        await InsertAsync(conn, input, h.CancellationToken, isAuto: true);
                }
            }
            await tx.CommitAsync(h.CancellationToken);
            Invalidate();
        });

        ctx.Endpoints.Map(r =>
        {
            r.MapGet("/redirects", async (string? search, string? status, int? page, IDbConnectionFactory db, CancellationToken ct) =>
            {
                var p = Math.Max(1, page ?? 1);
                var where = "where (@st = '' or status = @st) and (@q = '' or sources::text ilike @like or target ilike @like or coalesce(notes,'') ilike @like)";
                var args = new (string, object?)[] { ("st", status ?? ""), ("q", search ?? ""), ("like", $"%{search}%") };
                await using var conn = await db.OpenAsync(ct);
                var total = await Db.ScalarAsync<long>(conn, $"select count(*) from {Table} {where}", ct, args);
                var items = await Db.QueryAsync(conn, $"select {Cols} from {Table} {where} order by updated_at desc limit 50 offset @o", Read, ct, [.. args, ("o", (p - 1) * 50)]);
                var counts = await Db.QueryAsync(conn, $"select status, count(*) from {Table} group by status", r => (r.GetString(0), r.GetInt64(1)), ct);
                return Results.Ok(new { items, total, page = p, totalPages = (int)Math.Ceiling(total / 50.0), counts = counts.ToDictionary(x => x.Item1, x => x.Item2), statusCodes = StatusCodes() });
            }).RequireCapability(Caps.Redirects);

            r.MapPost("/redirects", async (RedirectInput input, IDbConnectionFactory db, IOptionStore options, IHookBus hooks, CancellationToken ct) =>
            {
                var site = await SiteAsync(options, ct);
                await using var conn = await db.OpenAsync(ct);
                await using var tx = await BeginWriteAsync(conn, ct);
                if (Validate(input, ActiveRules(await ReadRowsAsync(conn, ct)), site) is { } err) return err;
                var id = await InsertAsync(conn, input, ct);
                await tx.CommitAsync(ct);
                await ChangedAsync(hooks, ct);
                return Results.Ok(new { id });
            }).RequireCapability(Caps.Redirects);

            r.MapPut("/redirects/{id:long}", async (long id, RedirectInput input, IDbConnectionFactory db, IOptionStore options, IHookBus hooks, CancellationToken ct) =>
            {
                var site = await SiteAsync(options, ct);
                await using var conn = await db.OpenAsync(ct);
                await using var tx = await BeginWriteAsync(conn, ct);
                if (Validate(input, ActiveRules(await ReadRowsAsync(conn, ct)), site, id) is { } err) return err;
                var n = await Db.ExecAsync(conn, $"update {Table} set sources = @s::jsonb, target = @t, type = @ty, status = @st, notes = @n, updated_at = now() where id = @id", ct,
                    ("s", SourcesJson(input)), ("t", CleanTarget(input)), ("ty", input.Type), ("st", input.Status), ("n", input.Notes), ("id", id));
                await tx.CommitAsync(ct);
                await ChangedAsync(hooks, ct);
                return n == 0 ? Results.NotFound() : Results.NoContent();
            }).RequireCapability(Caps.Redirects);

            r.MapDelete("/redirects/{id:long}", async (long id, IDbConnectionFactory db, IHookBus hooks, CancellationToken ct) =>
            {
                await using var conn = await db.OpenAsync(ct);
                await Db.ExecAsync(conn, $"delete from {Table} where id = @id", ct, ("id", id));
                await ChangedAsync(hooks, ct);
                return Results.NoContent();
            }).RequireCapability(Caps.Redirects);

            r.MapPost("/redirects/bulk", async (BulkInput input, IDbConnectionFactory db, IOptionStore options, IHookBus hooks, CancellationToken ct) =>
            {
                var ids = input.Ids.Take(1000).ToArray();
                await using var conn = await db.OpenAsync(ct);
                if (input.Action == "activate")
                {
                    var site = await SiteAsync(options, ct);
                    await using var tx = await BeginWriteAsync(conn, ct);
                    var rows = await ReadRowsAsync(conn, ct);
                    var rules = ActiveRules(rows);
                    foreach (var row in rows.Where(row => row.Status != "active" && ids.Contains(row.Id)))
                    {
                        var active = new RedirectInput(row.Sources, row.Target, row.Type);
                        if (Validate(active, rules, site, row.Id) is { } err) return err;
                        rules.Add(Compile(row));
                    }
                    var affected = await Db.ExecAsync(conn, $"update {Table} set status = 'active', updated_at = now() where id = any(@ids)", ct, ("ids", ids));
                    await tx.CommitAsync(ct);
                    await ChangedAsync(hooks, ct);
                    return Results.Ok(new { affected });
                }
                var sql = input.Action switch
                {
                    "deactivate" => $"update {Table} set status = 'inactive', updated_at = now() where id = any(@ids)",
                    "delete" => $"delete from {Table} where id = any(@ids)",
                    "reset" => $"update {Table} set hits = 0, last_accessed_at = null where id = any(@ids)",
                    _ => null,
                };
                if (sql is null) return Results.BadRequest();
                var n = await Db.ExecAsync(conn, sql, ct, ("ids", ids));
                await ChangedAsync(hooks, ct);
                return Results.Ok(new { affected = n });
            }).RequireCapability(Caps.Redirects);

            // Kiểm tra một đường dẫn sẽ được chuyển hướng tới đâu
            r.MapPost("/redirects/test", async (PathInput input, IDbConnectionFactory db, IOptionStore options, CancellationToken ct) =>
            {
                var settings = await SeoSettings.LoadAsync(options, ct);
                var site = await SiteAsync(options, ct);
                var path = input.Path ?? "/";
                var match = SeoSettings.Bool(settings["modules"]?["redirections"], true)
                    ? RedirectMatching.Resolve(await RulesAsync(db, ct, force: true), path, site) : null;
                if (match is not { } m) return Results.Ok(new { matched = false });
                var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(path.Split('#')[0].Split('?', 2).ElementAtOrDefault(1));
                var target = m.Rule.Gone ? null : SeoSettings.Bool(settings["redirections"]?["keepQuery"], true)
                    ? RedirectMatching.KeepQuery(m.Target, query.Where(pair => pair.Key != "path" && pair.Value.Count == 1 && pair.Value[0]?.Length > 0)
                        .Select(pair => KeyValuePair.Create(pair.Key, pair.Value[0]!)))
                    : m.Target;
                return Results.Ok(new { matched = true, id = m.Rule.Id, target, type = EffectiveStatus(m.Rule.Type) });
            }).RequireCapability(Caps.Redirects);

            // CSV: source,target,type,comparison,status,ignore_case,rule — rows sharing a "rule" key form one rule with several sources
            r.MapGet("/redirects/export", async (IDbConnectionFactory db, CancellationToken ct) =>
            {
                await using var conn = await db.OpenAsync(ct);
                var rows = await Db.QueryAsync(conn, $"select {Cols} from {Table} order by id", Read, ct);
                return Results.Ok(new { csv = ExportCsv(rows), count = rows.Count });
            }).RequireCapability(Caps.Redirects);

            r.MapPost("/redirects/import", async (ImportInput body, IDbConnectionFactory db, IOptionStore options, IHookBus hooks, CancellationToken ct) =>
            {
                var text = body.Csv ?? "";
                if (text.Length > 5_000_000) return Results.Json(new { title = Text.T("ecomcx-seo:redirects.file_too_large_max_5mb") }, statusCode: 413);
                var site = await SiteAsync(options, ct);
                await using var conn = await db.OpenAsync(ct);
                // One transaction: the preview rolls back, the real import commits all rules or none
                await using var tx = await BeginWriteAsync(conn, ct);
                var existing = await ReadRowsAsync(conn, ct);
                var rules = ActiveRules(existing);
                var taken = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (var row in existing) foreach (var src in row.Sources) taken.TryAdd(SourceKey(src), row.Id);
                var (parsed, invalid) = ParseImport(text);
                var errors = invalid.Select(line => new ImportProblem(line, "", Text.T("ecomcx-seo:redirects.import_unreadable_row"))).ToList();
                var duplicates = new List<ImportProblem>();
                var added = 0;
                foreach (var (line, input) in parsed)
                {
                    var fresh = new List<RedirectSource>();
                    foreach (var src in input.Sources)
                    {
                        var clean = src with { Pattern = src.Comparison == "regex" ? src.Pattern.Trim() : Normalize(src.Pattern) };
                        if (taken.TryGetValue(SourceKey(clean), out var owner))
                            duplicates.Add(new(line, clean.Pattern, owner > 0 ? Text.T("ecomcx-seo:redirects.import_duplicate_existing", new { id = owner }) : Text.T("ecomcx-seo:redirects.import_duplicate_in_file")));
                        else { fresh.Add(clean); taken[SourceKey(clean)] = 0; }
                    }
                    if (fresh.Count == 0) continue;
                    var rule = input with { Sources = fresh };
                    if (Validate(rule, rules, site) is not null)
                    {
                        errors.Add(new(line, fresh[0].Pattern, Text.T("ecomcx-seo:redirects.import_invalid_rule")));
                        foreach (var src in fresh) taken.Remove(SourceKey(src));
                        continue;
                    }
                    var id = await InsertAsync(conn, rule, ct);
                    if (rule.Status == "active") rules.Add(ToRule(id, rule));
                    added++;
                }
                if (body.DryRun) await tx.RollbackAsync(ct);
                else
                {
                    await tx.CommitAsync(ct);
                    if (added > 0) await ChangedAsync(hooks, ct);
                }
                return Results.Ok(new
                {
                    dryRun = body.DryRun, added, skipped = duplicates.Count + errors.Count,
                    duplicates = duplicates.Take(200), errors = errors.Take(200), duplicateCount = duplicates.Count, errorCount = errors.Count,
                });
            }).RequireCapability(Caps.Redirects);
        });
    }

    private const string Cols = "id, sources, target, type, status, hits, is_auto, notes, created_at, updated_at, last_accessed_at";
    private static RedirectRow Read(DbDataReader r) => new(r.GetInt64(0), JsonSerializer.Deserialize<List<RedirectSource>>(r.GetString(1), SeoSettings.Json) ?? [],
        r.GetString(2), r.GetInt32(3), r.GetString(4), r.GetInt64(5), r.GetBoolean(6), r.Str(7), r.GetFieldValue<DateTimeOffset>(8), r.GetFieldValue<DateTimeOffset>(9), r.Time(10));

    internal static Task<List<RedirectRow>> ReadRowsAsync(DbConnection conn, CancellationToken ct, bool activeOnly = false) =>
        Db.QueryAsync(conn, $"select {Cols} from {Table} {(activeOnly ? "where status = 'active'" : "")} order by id", Read, ct);

    internal static async Task<DbTransaction> BeginWriteAsync(DbConnection conn, CancellationToken ct)
    {
        var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            // Serialize validation and writes across all API instances.
            await Db.ExecAsync(conn, $"lock table {Table} in share row exclusive mode", ct);
            return tx;
        }
        catch
        {
            await tx.DisposeAsync();
            throw;
        }
    }

    internal static Task<long> InsertAsync(DbConnection conn, RedirectInput input, CancellationToken ct,
        bool isAuto = false, long hits = 0, DateTimeOffset? created = null, DateTimeOffset? lastHit = null) =>
        Db.ScalarAsync<long>(conn, $"""
            insert into {Table} (sources, target, type, status, notes, is_auto, hits, created_at, last_accessed_at)
            values (@s::jsonb, @t, @ty, @st, @n, @auto, @hits, coalesce(@created::timestamptz, now()), @last::timestamptz) returning id
            """, ct, ("s", SourcesJson(input)), ("t", CleanTarget(input)), ("ty", input.Type), ("st", input.Status),
            ("n", input.Notes), ("auto", isAuto), ("hits", hits), ("created", created), ("last", lastHit));

    private static IEnumerable<RedirectSource> CleanSources(RedirectInput input) =>
        input.Sources.Select(s => s with { Pattern = s.Comparison == "regex" ? s.Pattern.Trim() : Normalize(s.Pattern) });

    private static string SourcesJson(RedirectInput input) => JsonSerializer.Serialize(CleanSources(input), SeoSettings.Json);
    private static string CleanTarget(RedirectInput input) => input.Type is 410 or 451 ? "" : input.Target?.Trim() ?? "";
    internal static RedirectRule ToRule(long id, RedirectInput input) => RedirectMatching.Compile(id, CleanSources(input), CleanTarget(input), input.Type);
    private static RedirectRule Compile(RedirectRow row) => RedirectMatching.Compile(row.Id, row.Sources, row.Target, row.Type);
    internal static List<RedirectRule> ActiveRules(IEnumerable<RedirectRow> rows) => rows.Where(r => r.Status == "active").Select(Compile).ToList();

    private static bool ComparisonOk(string c) => c is "exact" or "contains" or "start" or "end" or "regex";

    internal static IResult? Validate(RedirectInput input, IReadOnlyList<RedirectRule> active, Uri? site, long id = long.MaxValue)
    {
        var errors = new Dictionary<string, string[]>();
        if (input.Sources is null || input.Sources.Count == 0 || input.Sources.Any(s => s is null || string.IsNullOrWhiteSpace(s.Pattern) || s.Pattern.Length > 2000))
            errors["sources"] = [Text.T("ecomcx-seo:redirects.enter_at_least_one_source")];
        else if (input.Sources.Any(s => !ComparisonOk(s.Comparison)))
            errors["sources"] = [Text.T("ecomcx-seo:redirects.invalid_match_type")];
        else if (input.Sources.Any(s => s.Comparison == "regex" && RedirectMatching.CompileRegex(s.Pattern, s.IgnoreCase) is null))
            errors["sources"] = [Text.T("ecomcx-seo:redirects.invalid_regular_expression")];

        if (!Types.Contains(input.Type)) errors["type"] = [Text.T("ecomcx-seo:redirects.the_redirect_type_must_be")];
        if (input.Type is not (410 or 451))
        {
            var target = CleanTarget(input);
            if (target.Length == 0) errors["target"] = [Text.T("ecomcx-seo:redirects.enter_a_redirect_target")];
            else if (!RedirectMatching.IsTarget(target)) errors["target"] = [Text.T("ecomcx-seo:redirects.the_target_must_be_a")];
            else if (!errors.ContainsKey("sources") && RedirectMatching.WouldLoop(ToRule(id, input), active, site))
                errors["target"] = [Text.T("ecomcx-seo:redirects.redirect_loop")];
        }
        if (input.Status is not ("active" or "inactive")) errors["status"] = [Text.T("ecomcx-seo:redirects.invalid_status")];
        return errors.Count > 0 ? Results.Json(new { title = Text.T("ecomcx-seo:redirects.invalid_data"), errors }, statusCode: 422) : null;
    }

    public static string Normalize(string path) => RedirectMatching.Normalize(path);

    internal static async Task<Uri?> SiteAsync(IOptionStore options, CancellationToken ct) =>
        RedirectMatching.WebUri(await IndexNow.SiteUrlAsync(options, ct));

    private static async Task<RuleIndex> RulesAsync(IDbConnectionFactory db, CancellationToken ct, bool force = false)
    {
        var cached = _rules;
        if (!force && cached is not null && DateTimeOffset.UtcNow - _loadedAt < TimeSpan.FromSeconds(30)) return cached;
        await LoadLock.WaitAsync(ct);
        try
        {
            if (!force && _rules is { } again && DateTimeOffset.UtcNow - _loadedAt < TimeSpan.FromSeconds(30)) return again;
            await using var conn = await db.OpenAsync(ct);
            var rules = new RuleIndex(ActiveRules(await ReadRowsAsync(conn, ct, activeOnly: true)));
            _rules = rules;
            _loadedAt = DateTimeOffset.UtcNow;
            return rules;
        }
        finally { LoadLock.Release(); }
    }

    internal static async Task<bool> IsGoneAsync(IDbConnectionFactory db, string path, Uri? site, CancellationToken ct) =>
        RedirectMatching.Resolve(await RulesAsync(db, ct), path, site) is { Rule.Gone: true };

    private static async Task CountHitAsync(IDbConnectionFactory db, long id)
    {
        try
        {
            await using var conn = await db.OpenAsync(CancellationToken.None);
            await Db.ExecAsync(conn, $"update {Table} set hits = hits + 1, last_accessed_at = now() where id = @id", CancellationToken.None, ("id", id));
        }
        catch { /* đếm lượt không được thì bỏ qua, không ảnh hưởng chuyển hướng */ }
    }

    private static string Csv(string v) => v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;

    public sealed record ImportProblem(int Line, string Source, string Reason);

    private static string SourceKey(RedirectSource s) => $"{s.Comparison}\u0001{(s.IgnoreCase ? s.Pattern.ToLowerInvariant() : s.Pattern)}";

    internal static string ExportCsv(IEnumerable<RedirectRow> rows)
    {
        var sb = new StringBuilder("source,target,type,comparison,status,ignore_case,rule\n");
        foreach (var row in rows)
            foreach (var src in row.Sources)
                sb.Append(Csv(src.Pattern)).Append(',').Append(Csv(row.Target)).Append(',').Append(row.Type).Append(',').Append(src.Comparison)
                    .Append(',').Append(row.Status).Append(',').Append(src.IgnoreCase ? "true" : "false").Append(',').Append(row.Id).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// Reads the export format (and the older 2–5 column one). Consecutive rows with the same "rule" key become one rule;
    /// target, type and status come from its first row. Returns line numbers of rows that could not be read.
    /// </summary>
    internal static (List<(int Line, RedirectInput Input)> Rules, List<int> Invalid) ParseImport(string text)
    {
        var rules = new List<(int, RedirectInput)>();
        var invalid = new List<int>();
        var lines = text.Split('\n');
        string? group = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Trim().Length == 0) continue;
            var cols = ParseCsvLine(line);
            if (cols[0].Equals("source", StringComparison.OrdinalIgnoreCase)) continue;
            if (cols.Count < 2 || cols[0].Length == 0) { invalid.Add(i + 1); group = null; continue; }
            var cmp = cols.Count > 3 && ComparisonOk(cols[3]) ? cols[3] : "exact";
            var ignoreCase = !(cols.Count > 5 && cols[5].Equals("false", StringComparison.OrdinalIgnoreCase));
            var source = new RedirectSource(cols[0], cmp, ignoreCase);
            var key = cols.Count > 6 && cols[6].Length > 0 ? cols[6] : null;
            if (key is not null && key == group && rules.Count > 0)
            {
                var (first, last) = rules[^1];
                rules[^1] = (first, last with { Sources = [.. last.Sources, source] });
                continue;
            }
            var type = cols.Count > 2 && int.TryParse(cols[2], out var t) && Types.Contains(t) ? t : 301;
            rules.Add((i + 1, new RedirectInput([source], cols[1], type, cols.Count > 4 && cols[4] == "inactive" ? "inactive" : "active")));
            group = key;
        }
        return (rules, invalid);
    }

    private static List<string> ParseCsvLine(string line)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { cols.Add(sb.ToString().Trim()); sb.Clear(); }
            else sb.Append(c);
        }
        cols.Add(sb.ToString().Trim());
        return cols;
    }
}
