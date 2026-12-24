using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.RegularExpressions;
using Cms.Plugin.Sdk;
using Cms.Plugin.Sdk.Contracts;
using Cms.Plugin.Sdk.Hooks;
using Cms.Plugin.Sdk.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Cms.Plugin.Sdk.Localization;
namespace EcomcxSeo;

public sealed record NotFoundRow(long Id, string Uri, long Hits, string? Referer, string? UserAgent, string? Ip, DateTimeOffset FirstSeen, DateTimeOffset LastSeen);
public sealed record NotFoundRedirectInput(List<long> Ids, string Target, int Type = 301);

/// <summary>Theo dõi 404: website báo đường dẫn không tồn tại (core action resolve.notfound) → ghi nhận để sửa link hỏng / tạo chuyển hướng.</summary>
public static partial class Monitor404
{
    public const string Table = "ecx_seo_404";

    // Hits are counted in memory and written in one statement every few seconds, so a crawler hammering
    // missing URLs costs one upsert per batch instead of one per request.
    private sealed class Pending
    {
        public long Hits;
        public string? Referer, UserAgent, Ip;
        public DateTimeOffset First, Last;
        public bool Flushed;
    }

    private static readonly ConcurrentDictionary<string, Pending> Buffer = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim FlushGate = new(1, 1);
    internal static TimeSpan FlushDelay = TimeSpan.FromSeconds(10);
    private const int FlushAt = 500, BotSample = 10;
    private static int _scheduled;
    private static long _lastCleanup;

    [GeneratedRegex(@"bot\b|bot/|crawl|spider|slurp|facebookexternalhit|bingpreview|mediapartners|headless|python-requests|curl/|wget/|go-http-client|okhttp|scrapy|ahrefs|semrush|mj12",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BotAgent();

    internal static bool IsBot(string? userAgent) => userAgent is { Length: > 0 } ua && BotAgent().IsMatch(ua);

    /// <summary>
    /// Counts one 404 in memory. Bots: the first 10 hits of a URL in each batch are counted exactly (new broken links
    /// still show up with true small counts); after that bot hits are sampled 1 in 10 and counted ×10.
    /// </summary>
    internal static void Record(string uri, string? referer, string? userAgent, string? ip, bool sampledBot, IServiceScopeFactory scopes)
    {
        Record(uri, referer, userAgent, ip, sampledBot, () => FlushSafeAsync(scopes));
    }

    internal static void Record(string uri, string? referer, string? userAgent, string? ip, bool sampledBot, Func<Task> flush)
    {
        long weight = 1;
        // Small counts stay exact: sampling starts once a URL has had 10 hits in this batch
        if (sampledBot && Buffer.TryGetValue(uri, out var seen) && Interlocked.Read(ref seen.Hits) >= BotSample)
        {
            if (Random.Shared.Next(BotSample) != 0) return;
            weight = BotSample;
        }
        var now = DateTimeOffset.UtcNow;
        while (true)
        {
            var entry = Buffer.GetOrAdd(uri, _ => new Pending { First = now, Last = now });
            lock (entry)
            {
                if (entry.Flushed) continue; // taken by a flush that just ran: start a new entry
                entry.Hits += weight;
                entry.Last = now;
                entry.Referer = referer ?? entry.Referer;
                entry.UserAgent = userAgent ?? entry.UserAgent;
                entry.Ip = ip ?? entry.Ip;
            }
            break;
        }
        if (Buffer.Count >= FlushAt) _ = flush();
        else if (Interlocked.CompareExchange(ref _scheduled, 1, 0) == 0)
            _ = Task.Run(async () =>
            {
                await Task.Delay(FlushDelay);
                Volatile.Write(ref _scheduled, 0);
                await flush();
            });
    }

    private static async Task FlushSafeAsync(IServiceScopeFactory scopes)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await FlushAsync(scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>(),
                scope.ServiceProvider.GetRequiredService<IOptionStore>(), CancellationToken.None);
        }
        catch { /* counting 404s must never break a request; the next batch retries cleanup */ }
    }

    /// <summary>Writes buffered hits in one upsert, then (at most hourly) drops rows past the age and row limits.</summary>
    internal static async Task FlushAsync(IDbConnectionFactory db, IOptionStore options, CancellationToken ct)
    {
        await FlushGate.WaitAsync(ct);
        try
        {
            var batch = new List<(string Uri, Pending Hit)>();
            foreach (var key in Buffer.Keys)
                if (Buffer.TryRemove(key, out var entry))
                    lock (entry) { entry.Flushed = true; batch.Add((key, entry)); }
            var cleanup = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Interlocked.Read(ref _lastCleanup) > 3_600_000 || _lastCleanup == 0;
            if (batch.Count == 0 && !cleanup) return;
            DbConnection conn;
            try
            {
                conn = await db.OpenAsync(ct);
                if (batch.Count > 0) await WriteAsync(conn, batch, ct);
            }
            // Ghi không được (mất kết nối, cơ sở dữ liệu chỉ đọc…): trả lượt đếm về bộ nhớ cho đợt sau
            catch { Restore(batch); throw; }
            await using var opened = conn;
            if (!cleanup) return;
            Interlocked.Exchange(ref _lastCleanup, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            var cfg = (await SeoSettings.LoadAsync(options, ct))["monitor404"];
            var days = Math.Clamp(SeoSettings.Int(cfg?["maxAgeDays"], 90), 0, 3650);
            if (days > 0)
                await Db.ExecAsync(conn, $"delete from {Table} where last_seen < now() - make_interval(days => @d)", ct, ("d", days));
            var limit = Math.Clamp(SeoSettings.Int(cfg?["limit"], 1000), 100, 100_000);
            await Db.ExecAsync(conn, $"delete from {Table} where id in (select id from {Table} order by last_seen desc offset @l)", ct, ("l", limit));
        }
        finally { FlushGate.Release(); }
    }

    private static async Task WriteAsync(DbConnection conn, List<(string Uri, Pending Hit)> batch, CancellationToken ct) =>
        await Db.ExecAsync(conn, $"""
                    insert into {Table} (uri, hits, referer, user_agent, ip, first_seen, last_seen)
                    select * from unnest(@u::text[], @h::bigint[], @r::text[], @ua::text[], @ip::text[], @f::timestamptz[], @l::timestamptz[])
                    on conflict (uri) do update set hits = {Table}.hits + excluded.hits, last_seen = greatest({Table}.last_seen, excluded.last_seen),
                        referer = coalesce(excluded.referer, {Table}.referer), user_agent = coalesce(excluded.user_agent, {Table}.user_agent), ip = coalesce(excluded.ip, {Table}.ip)
                    """, ct, ("u", batch.Select(b => b.Uri).ToArray()), ("h", batch.Select(b => b.Hit.Hits).ToArray()),
                    ("r", batch.Select(b => b.Hit.Referer).ToArray()), ("ua", batch.Select(b => b.Hit.UserAgent).ToArray()),
                    ("ip", batch.Select(b => b.Hit.Ip).ToArray()), ("f", batch.Select(b => b.Hit.First).ToArray()), ("l", batch.Select(b => b.Hit.Last).ToArray()));

    private static void Restore(List<(string Uri, Pending Hit)> batch)
    {
        foreach (var (uri, lost) in batch)
        {
            var entry = Buffer.GetOrAdd(uri, _ => new Pending { First = lost.First, Last = lost.Last });
            lock (entry)
            {
                entry.Hits += lost.Hits;
                if (lost.First < entry.First) entry.First = lost.First;
                if (lost.Last > entry.Last) entry.Last = lost.Last;
                entry.Referer ??= lost.Referer;
                entry.UserAgent ??= lost.UserAgent;
                entry.Ip ??= lost.Ip;
            }
        }
    }

    internal static void ForceCleanup() => Interlocked.Exchange(ref _lastCleanup, 0);

    /// <summary>Drops hits not yet written (after the list is cleared or rows are deleted).</summary>
    internal static void DiscardPending(IEnumerable<string>? uris = null)
    {
        foreach (var key in uris ?? Buffer.Keys) Buffer.TryRemove(key, out _);
    }

    public static void Register(IPluginContext ctx)
    {
        ctx.Migrations.Add("002_404", $"""
            create table if not exists {Table} (
                id bigserial primary key,
                uri text not null unique,
                hits bigint not null default 1,
                referer text,
                user_agent text,
                ip text,
                first_seen timestamptz not null default now(),
                last_seen timestamptz not null default now()
            );
            create index if not exists ix_{Table}_last on {Table} (last_seen desc);
            """, $"drop table if exists {Table}");

        ctx.Hooks.On<NotFoundEvent>(HookNames.NotFound, async (e, h) =>
        {
            var s = await SeoSettings.LoadAsync(h.Services.GetRequiredService<IOptionStore>(), h.CancellationToken);
            if (!SeoSettings.Bool(s["modules"]?["monitor404"], true)) return;
            var cfg = s["monitor404"]!;
            var uri = SeoSettings.Bool(cfg["ignoreQuery"], true) ? e.Path.Split('?')[0] : e.Path;
            if (uri.Length > 1000 || Ignored(uri, SeoSettings.Strings(cfg["ignore"]))) return;
            var db = h.Services.GetRequiredService<IDbConnectionFactory>();
            if (await Redirects.IsGoneAsync(db, uri, await Redirects.SiteAsync(h.Services.GetRequiredService<IOptionStore>(), h.CancellationToken), h.CancellationToken)) return; // 410/451 là chủ ý, không phải link hỏng
            var advanced = SeoSettings.Str(cfg["mode"], "simple") == "advanced";
            Record(uri, e.Referer, advanced ? e.UserAgent : null, advanced ? e.Ip : null,
                SeoSettings.Bool(cfg["sampleBots"], true) && IsBot(e.UserAgent), h.Services.GetRequiredService<IServiceScopeFactory>());
        });

        ctx.Endpoints.Map(r =>
        {
            r.MapGet("/404", async (string? search, string? sort, int? page, IDbConnectionFactory db, IOptionStore options, CancellationToken ct) =>
            {
                await FlushAsync(db, options, ct);
                var p = Math.Max(1, page ?? 1);
                var order = sort == "hits" ? "hits desc, last_seen desc" : "last_seen desc";
                await using var conn = await db.OpenAsync(ct);
                var args = new (string, object?)[] { ("q", search ?? ""), ("like", $"%{search}%") };
                var where = "where (@q = '' or uri ilike @like or coalesce(referer,'') ilike @like)";
                var total = await Db.ScalarAsync<long>(conn, $"select count(*) from {Table} {where}", ct, args);
                var hits = await Db.ScalarAsync<long?>(conn, $"select sum(hits) from {Table}", ct) ?? 0;
                var today = await Db.ScalarAsync<long>(conn, $"select count(*) from {Table} where last_seen > now() - interval '1 day'", ct);
                var items = await Db.QueryAsync(conn, $"select id, uri, hits, referer, user_agent, ip, first_seen, last_seen from {Table} {where} order by {order} limit 50 offset @o",
                    r => new NotFoundRow(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.Str(3), r.Str(4), r.Str(5), r.GetFieldValue<DateTimeOffset>(6), r.GetFieldValue<DateTimeOffset>(7)),
                    ct, [.. args, ("o", (p - 1) * 50)]);
                return Results.Ok(new { items, total, hits, today, page = p, totalPages = (int)Math.Ceiling(total / 50.0), statusCodes = Redirects.StatusCodes() });
            }).RequireCapability(Caps.Monitor404);

            r.MapPost("/404/delete", async (BulkInput input, IDbConnectionFactory db, CancellationToken ct) =>
            {
                await using var conn = await db.OpenAsync(ct);
                var n = await Db.ExecAsync(conn, $"delete from {Table} where id = any(@ids)", ct, ("ids", input.Ids.Take(1000).ToArray()));
                return Results.Ok(new { affected = n });
            }).RequireCapability(Caps.Monitor404);

            r.MapPost("/404/clear", async (IDbConnectionFactory db, CancellationToken ct) =>
            {
                DiscardPending();
                await using var conn = await db.OpenAsync(ct);
                await Db.ExecAsync(conn, $"truncate {Table}", ct);
                return Results.NoContent();
            }).RequireCapability(Caps.Monitor404);

            // Tạo một quy tắc chuyển hướng gom các URL 404 đã chọn, rồi xoá chúng khỏi danh sách
            r.MapPost("/404/redirect", async (NotFoundRedirectInput input, IDbConnectionFactory db, IOptionStore options, IHookBus hooks, CancellationToken ct) =>
            {
                var site = await Redirects.SiteAsync(options, ct);
                await using var conn = await db.OpenAsync(ct);
                await using var tx = await Redirects.BeginWriteAsync(conn, ct);
                var rows = await Db.QueryAsync(conn, $"select id, uri from {Table} where id = any(@ids) order by id for update",
                    r => (Id: r.GetInt64(0), Uri: r.GetString(1)), ct, ("ids", input.Ids.Take(500).ToArray()));
                if (rows.Count == 0) return Results.NotFound();

                var rules = Redirects.ActiveRules(await Redirects.ReadRowsAsync(conn, ct, activeOnly: true));
                var template = new RedirectInput([], input.Target, input.Type, Notes: Text.T("ecomcx-seo:monitor404.created_from_404_monitor"));
                var accepted = ValidSources(rows, template, rules, site);
                var redirect = template with { Sources = accepted.Select(x => x.Source).Distinct().ToList() };
                if (Redirects.Validate(redirect, rules, site) is { } err) return err;

                var id = await Redirects.InsertAsync(conn, redirect, ct);
                await Db.ExecAsync(conn, $"delete from {Table} where id = any(@ids)", ct, ("ids", accepted.Select(row => row.Id).ToArray()));
                await tx.CommitAsync(ct);
                await Redirects.ChangedAsync(hooks, ct);
                return Results.Ok(new { id, sources = redirect.Sources.Count });
            }).RequireCapability(Caps.Monitor404).RequireCapability(Caps.Redirects);
        });
    }

    internal static List<(long Id, RedirectSource Source)> ValidSources(IEnumerable<(long Id, string Uri)> rows,
        RedirectInput template, IReadOnlyList<RedirectRule> rules, Uri? site)
    {
        var accepted = new List<(long, RedirectSource)>();
        foreach (var row in rows)
        {
            if (!row.Uri.StartsWith('/') || !RedirectMatching.IsTarget(row.Uri)) continue;
            var source = new RedirectSource(Redirects.Normalize(row.Uri));
            if (Redirects.Validate(template with { Sources = [source] }, rules, site) is null)
                accepted.Add((row.Id, source));
        }
        return accepted;
    }

    /// <summary>Mẫu bỏ qua: chứa chuỗi, hoặc "re:" + biểu thức chính quy (vd re:^/old-).</summary>
    private static bool Ignored(string uri, IEnumerable<string> patterns)
    {
        foreach (var p in patterns)
        {
            if (p.StartsWith("re:"))
            {
                try { if (Regex.IsMatch(uri, p[3..], RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50))) return true; }
                catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { /* mẫu sai → bỏ qua mẫu */ }
            }
            else if (uri.Contains(p, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
