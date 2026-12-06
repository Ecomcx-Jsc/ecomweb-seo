using System.Text.RegularExpressions;

namespace EcomcxSeo;

/// <summary>
/// Content types that the dashboard, audit and bulk editor cover. The admin sends the public post types from
/// /admin/bootstrap (products and custom types included); without them the plugin falls back to post and page.
/// </summary>
internal static partial class ContentScope
{
    private static readonly string[] Fallback = ["post", "page"];

    [GeneratedRegex("^[a-z][a-z0-9_-]{0,31}$")]
    private static partial Regex TypeName();

    public static string[] Types(string? csv)
    {
        var types = (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => TypeName().IsMatch(t)).Distinct(StringComparer.Ordinal).Take(30).ToArray();
        return types.Length > 0 ? types : Fallback;
    }

    /// <summary>SQL fragments over posts.meta for the SEO data. The JSON may be hand-edited, so read it defensively.</summary>
    public static string Score => $"case when jsonb_typeof(meta->'{SeoMeta.MetaKey}'->'score') = 'number' then (meta->'{SeoMeta.MetaKey}'->>'score')::numeric end";
    public static string NoDescription => $"coalesce(meta->'{SeoMeta.MetaKey}'->>'description', '') = '' and coalesce(excerpt, '') = ''";
    public static string NoKeyword => $"case when jsonb_typeof(meta->'{SeoMeta.MetaKey}'->'focusKeywords') = 'array' then jsonb_array_length(meta->'{SeoMeta.MetaKey}'->'focusKeywords') else 0 end = 0";

    /// <summary>Bulk editor filter → SQL condition (server side, so it covers every page, not only the one shown).</summary>
    public static string? Filter(string? filter) => filter switch
    {
        "noDescription" => $"coalesce(meta->'{SeoMeta.MetaKey}'->>'description', '') = ''",
        "noKeyword" => NoKeyword,
        "low" => $"({Score}) < 50",
        _ => null,
    };
}
