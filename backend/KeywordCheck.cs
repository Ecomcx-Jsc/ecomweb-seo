using Cms.Plugin.Sdk.Services;
using Microsoft.AspNetCore.Http;

namespace EcomcxSeo;

internal static class KeywordCheck
{
    internal sealed record Match(long Id, string Title, string Type);
    internal sealed record Candidate(long Id, string Title, string Type, long? AuthorId, string Status, bool HasPassword);

    public static async Task<IResult> HandleAsync(string kw, long? exclude, IDbConnectionFactory db, ICurrentUser user,
        IContentReader content, IServiceProvider services, CancellationToken ct)
    {
        var keyword = kw.Trim().ToLowerInvariant();
        if (keyword.Length is 0 or > 200) return Results.Ok(new { used = false, posts = Array.Empty<Match>() });
        var posts = new List<Match>();
        var visibility = new KeywordVisibility();
        const int batchSize = 50;
        for (var offset = 0; posts.Count < 5; offset += batchSize)
        {
            List<Candidate> candidates;
            await using (var conn = await db.OpenAsync(ct))
                candidates = await Db.QueryAsync(conn, $"""
                    select id, title, type, author_id, status, coalesce(password, '') <> '' from posts
                    where id <> @ex and status not in ('trash', 'auto-draft')
                      and lower(meta->'{SeoMeta.MetaKey}'->'focusKeywords'->>0) = @k
                    order by updated_at desc, id desc limit @size offset @offset
                    """, row => new Candidate(row.GetInt64(0), row.GetString(1), row.GetString(2),
                        row.IsDBNull(3) ? null : row.GetInt64(3), row.GetString(4), row.GetBoolean(5)),
                    ct, ("ex", exclude ?? 0), ("k", keyword), ("size", batchSize), ("offset", offset));
            foreach (var candidate in candidates)
            {
                if (visibility.CanReadUnpublished(user, candidate))
                    posts.Add(new(candidate.Id, candidate.Title, candidate.Type));
                else if (visibility.IsPublic(candidate.Status) && !candidate.HasPassword && await content.GetPostAsync(candidate.Id, ct) is { } published &&
                    !published.PasswordProtected)
                    posts.Add(new(published.Id, published.Title, published.Type));
                if (posts.Count == 5) break;
            }
            if (candidates.Count < batchSize) break;
        }
        return Results.Ok(new { used = posts.Count > 0, posts });
    }

}
