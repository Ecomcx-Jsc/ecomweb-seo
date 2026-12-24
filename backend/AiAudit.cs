using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cms.Plugin.Sdk.Services;

namespace EcomcxSeo;

/// <summary>Một bài như việc đọc và việc đề xuất của AI nhìn thấy.</summary>
internal sealed record SeoPost(long Id, string Type, string Title, string Slug, string Status, string Locale, string? Excerpt, string Text,
    JsonObject Seo, long? AuthorId, bool HasPassword, DateTimeOffset UpdatedAt)
{
    public string SeoTitle => SeoSettings.Str(Seo["title"]).Trim();
    public string Description => SeoSettings.Str(Seo["description"]).Trim();
    public string[] Keywords => SeoSettings.Strings(Seo["focusKeywords"]).Select(k => k.Trim()).Where(k => k.Length > 0).ToArray();
    public string Keyword => Keywords.FirstOrDefault() ?? "";
    public int? Score => Seo["score"] is JsonValue v && v.TryGetValue<double>(out var d) ? (int)d : null;
}

/// <summary>Giá trị website đang khai cho Google (mẫu tiêu đề/mô tả đã thay biến). Google có thể viết lại khi hiển thị.</summary>
internal sealed record Shown(string Title, string Description, bool Approximate);

/// <summary>Phân loại vấn đề SEO trên dữ liệu đã nạp; không đụng cơ sở dữ liệu nên kiểm thử được riêng.</summary>
internal static partial class SeoAudit
{
    public static readonly string[] Codes =
    [
        "no_title", "no_description", "no_keyword", "low_score", "unscored", "title_long", "title_short",
        "description_long", "description_short", "duplicate_title", "duplicate_description", "duplicate_keyword", "noindex",
    ];

    [GeneratedRegex(@"%([a-z0-9_]+(?:\([\w.-]+\))?)%", RegexOptions.IgnoreCase)] private static partial Regex Variable();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();

    private static string Excerpt(string text, int max = 155)
    {
        var t = Space().Replace(text, " ").Trim();
        if (t.Length <= max) return t;
        var cut = t[..(max + 1)];
        return cut[..Math.Max(cut.LastIndexOf(' '), max - 20)].TrimEnd(',', ';', ':', ' ') + "…";
    }

    private static string CleanSeparators(string s, string sep)
    {
        var o = Space().Replace(s, " ").Trim();
        if (sep.Length > 0)
        {
            var e = Regex.Escape(sep);
            o = Regex.Replace(o, $@"(?:\s*{e}\s*){{2,}}", _ => $" {sep} ");
            o = Regex.Replace(o, $@"^(?:\s*{e}\s*)+|(?:\s*{e}\s*)+$", "");
        }
        return Space().Replace(o, " ").Trim();
    }

    /// <summary>Thay biến như frontend/lib/vars.ts cho các biến tính được ở máy chủ; biến khác bị bỏ và đánh dấu "xấp xỉ".</summary>
    public static Shown ShownValues(SeoPost post, JsonObject settings, string siteName, string tagline)
    {
        var type = settings["titles"]?["postTypes"]?[post.Type];
        var sep = SeoSettings.Str(settings["general"]?["separator"], "-");
        if (sep.Length == 0) sep = "-";
        var approximate = false;
        string Render(string template) => CleanSeparators(Variable().Replace(template, m => m.Groups[1].Value.ToLowerInvariant() switch
        {
            "title" => post.Title,
            "sitename" => siteName,
            "sitedesc" => tagline,
            "sep" => sep,
            "excerpt" => Excerpt(string.IsNullOrWhiteSpace(post.Excerpt) ? post.Text : post.Excerpt!),
            "currentyear" => DateTime.UtcNow.Year.ToString(),
            "currentmonth" => DateTime.UtcNow.Month.ToString("00"),
            "id" => post.Id.ToString(),
            _ => Unknown(),
        }), sep);
        string Unknown() { approximate = true; return ""; }
        string Or(string value, string fallback) => value.Length > 0 ? value : fallback;
        var title = Render(Or(post.SeoTitle, Or(SeoSettings.Str(type?["title"]), "%title% %sep% %sitename%")));
        var description = Render(Or(post.Description, Or(SeoSettings.Str(type?["description"]), "%excerpt%")));
        return new(title.Length > 0 ? title : siteName, description.Length > 320 ? description[..320] : description, approximate);
    }

    private static string Same(string s) => Space().Replace(s, " ").Trim().ToLowerInvariant();

    /// <summary>Nhóm bài trùng nhau theo ngôn ngữ: "keyword" (từ khoá chính), "title" (tiêu đề hiển thị), "description" (mô tả tự nhập).</summary>
    public static List<(string Value, string Locale, List<SeoPost> Posts)> Duplicates(
        IReadOnlyList<SeoPost> posts, string kind, IReadOnlyDictionary<long, Shown> shown) =>
        posts.Select(p => (Post: p, Value: kind switch { "title" => shown[p.Id].Title, "description" => p.Description, _ => p.Keyword }))
            .Where(x => x.Value.Trim().Length > 0)
            .GroupBy(x => (Key: Same(x.Value), x.Post.Locale))
            .Where(g => g.Count() > 1)
            .Select(g => (g.MinBy(x => x.Post.Id).Value.Trim(), g.Key.Locale, g.Select(x => x.Post).OrderBy(p => p.Id).ToList()))
            .OrderByDescending(g => g.Item3.Count).ThenBy(g => g.Item1, StringComparer.Ordinal).ToList();

    public static Dictionary<long, List<string>> Classify(IReadOnlyList<SeoPost> posts, JsonObject settings, IReadOnlyDictionary<long, Shown> shown)
    {
        var found = posts.ToDictionary(p => p.Id, _ => new List<string>());
        foreach (var p in posts)
        {
            var list = found[p.Id];
            var title = shown[p.Id].Title.Length;
            var description = p.Description.Length;
            if (p.SeoTitle.Length == 0) list.Add("no_title");
            if (description == 0) list.Add("no_description");
            if (p.Keyword.Length == 0) list.Add("no_keyword");
            if (p.Score is < 50) list.Add("low_score");
            if (p.Score is null) list.Add("unscored");
            if (title > 60) list.Add("title_long");
            if (title < 30) list.Add("title_short");
            if (description > 160) list.Add("description_long");
            if (description is > 0 and < 120) list.Add("description_short");
            if (SeoSettings.PostNoindex(settings, p.Type, p.Seo, p.HasPassword)) list.Add("noindex");
        }
        foreach (var kind in new[] { "title", "description", "keyword" })
            foreach (var group in Duplicates(posts, kind, shown))
                foreach (var post in group.Posts) found[post.Id].Add("duplicate_" + kind);
        return found;
    }

    /// <summary>Cụm (tiêu đề hoặc từ khoá chính của bài khác) có thật trong nội dung bài này và chưa được liên kết.</summary>
    public static List<(SeoPost Target, string Anchor, string Sentence)> LinkSuggestions(SeoPost source, IReadOnlySet<long> linked, IReadOnlyList<SeoPost> others)
    {
        var result = new List<(SeoPost, string, string)>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var own = Same(source.Keyword);
        foreach (var other in others)
        {
            if (other.Id == source.Id || linked.Contains(other.Id) || other.Status != "publish" || other.Locale != source.Locale) continue;
            // Bài tranh cùng từ khoá: không gợi ý (chuyển chữ neo của mình cho đối thủ cùng nhà)
            if (own.Length > 0 && Same(other.Keyword) == own) continue;
            foreach (var phrase in new[] { other.Title.Trim(), other.Keyword })
            {
                if (WordCountOf(phrase) < 2 || own == Same(phrase)) continue;
                var match = Regex.Match(source.Text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(phrase)}(?![\p{{L}}\p{{N}}])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
                if (!match.Success || !taken.Add(match.Value)) continue;
                result.Add((other, match.Value, Around(source.Text, match.Index, match.Length)));
                break;
            }
        }
        return result;
    }

    private static int WordCountOf(string s) => Scoring.WordCount(s);

    private static string Around(string text, int at, int length)
    {
        var start = at;
        while (start > 0 && at - start < 120 && text[start - 1] is not ('.' or '!' or '?' or '\n')) start--;
        var end = at + length;
        while (end < text.Length && end - at < 160 && text[end] is not ('.' or '!' or '?' or '\n')) end++;
        return text[start..Math.Min(text.Length, end + 1)].Trim();
    }
}
