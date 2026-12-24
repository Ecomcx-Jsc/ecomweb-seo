using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace EcomcxSeo;

/// <summary>
/// Bộ chấm điểm của hộp SEO, chuyển từ frontend/lib/analysis.ts và text.ts để máy chủ giải thích được "vì sao điểm thấp".
/// Hai bên dùng chung ca kiểm test/fixtures/scoring.json; đổi một bên thì phải đổi bên kia.
/// </summary>
internal static partial class Scoring
{
    public sealed record Check(string Id, string Status, int Weight, double[] Args);
    public sealed record Result(int Score, IReadOnlyList<Check> Checks, int WordCount);

    public sealed record Input(string Keyword, string Title, string Description, string Slug, JsonNode? Content, string SiteUrl,
        bool? UsedByOther = null, bool CountLinks = true);

    public sealed record Link(string Href, string? Rel);
    public sealed class Extracted
    {
        public string Text = "";
        public List<string> Paragraphs = [];
        public List<(int Level, string Text)> Headings = [];
        public List<Link> Links = [];
        public List<string> ImageAlts = [];
        public int Videos;
        public bool HasToc;
    }

    private static readonly string[] PowerWords =
    [
        "bí mật", "bí quyết", "chứng minh", "đảm bảo", "độc quyền", "dễ dàng", "duy nhất", "hiệu quả", "hoàn hảo", "kinh ngạc", "mạnh mẽ", "miễn phí",
        "mới nhất", "nhanh chóng", "tốt nhất", "tuyệt vời", "toàn diện", "ưu đãi", "đáng kinh ngạc", "đơn giản", "chi tiết", "hướng dẫn", "cấp tốc", "gây sốc",
        "best", "free", "proven", "secret", "ultimate", "easy", "guide", "amazing", "essential", "complete", "powerful", "simple", "new", "exclusive", "instant",
    ];
    private static readonly string[] Sentiment =
    [
        "tốt", "tuyệt", "hay", "thành công", "hiệu quả", "lợi ích", "dễ", "yêu", "vui", "đẹp", "nhanh", "an toàn", "best", "great", "easy", "love", "success", "amazing", "happy",
        "sai lầm", "tệ", "nguy hiểm", "cảnh báo", "thất bại", "lỗi", "tránh", "đừng", "khủng khiếp", "mất", "worst", "avoid", "mistake", "fail", "bad", "warning", "never", "danger",
    ];

    /// <summary>Bỏ dấu tiếng Việt + chữ thường.</summary>
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (c is < '\u0300' or > '\u036f') sb.Append(c is 'đ' or 'Đ' ? 'd' : c);
        return sb.ToString().ToLowerInvariant();
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")] private static partial Regex Word();
    [GeneratedRegex(@"(?<=[.!?…])\s+")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"[^a-z0-9]+")] private static partial Regex NotSlug();
    [GeneratedRegex(@"<(script|style)[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase)] private static partial Regex ScriptTag();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"<h([1-6])[^>]*>([\s\S]*?)</h\1>", RegexOptions.IgnoreCase)] private static partial Regex HtmlHeading();
    [GeneratedRegex(@"<p[^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase)] private static partial Regex HtmlParagraph();
    [GeneratedRegex(@"<a\b[^>]*href=[""']([^""']+)[""'][^>]*>([\s\S]*?)</a>", RegexOptions.IgnoreCase)] private static partial Regex HtmlLink();
    [GeneratedRegex(@"rel=[""']([^""']+)", RegexOptions.IgnoreCase)] private static partial Regex Rel();
    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex HtmlImage();
    [GeneratedRegex(@"alt=[""']([^""']*)", RegexOptions.IgnoreCase)] private static partial Regex Alt();
    [GeneratedRegex(@"<iframe\b[^>]*src=[""']([^""']+)[""']", RegexOptions.IgnoreCase)] private static partial Regex Iframe();
    [GeneratedRegex(@"(?:youtube\.com/(?:watch\?v=|embed/|shorts/)|youtu\.be/)([\w-]{6,})|vimeo\.com")] private static partial Regex Video();
    [GeneratedRegex(@"\[toc\b|class=[""'][^""']*\btoc\b", RegexOptions.IgnoreCase)] private static partial Regex HtmlToc();
    [GeneratedRegex(@"^\[(ecx_)?toc\b", RegexOptions.IgnoreCase)] private static partial Regex TocShortcode();
    [GeneratedRegex(@"^https?://", RegexOptions.IgnoreCase)] private static partial Regex Absolute();
    [GeneratedRegex(@"^(mailto:|tel:|#)", RegexOptions.IgnoreCase)] private static partial Regex NotAPage();

    public static int WordCount(string s) => Word().Count(s);

    private static string Decode(string s) => s.Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">")
        .Replace("&quot;", "\"").Replace("&#39;", "'");
    private static string StripTags(string html) => Space().Replace(Decode(Tag().Replace(ScriptTag().Replace(html, " "), " ")), " ").Trim();

    private static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    private static string NodeText(JsonNode? n) => Str(n?["type"]) switch
    {
        "text" => Str(n?["text"]),
        "hardBreak" => " ",
        _ => n?["content"] is JsonArray a ? string.Concat(a.Select(NodeText)) : "",
    };

    public static Extracted Extract(JsonNode? doc, bool includeLinks = true)
    {
        var o = new Extracted();
        var texts = new List<string>();
        void Walk(JsonNode? n)
        {
            if (n is not JsonObject node) return;
            var attrs = node["attrs"] as JsonObject;
            var src = Str(attrs?["src"]);
            switch (Str(node["type"]))
            {
                case "heading":
                {
                    var t = NodeText(node).Trim();
                    o.Headings.Add((SeoSettings.Int(attrs?["level"], 2), t));
                    texts.Add(t);
                    return;
                }
                case "paragraph":
                {
                    var t = NodeText(node).Trim();
                    if (TocShortcode().IsMatch(t)) { o.HasToc = true; return; }
                    if (t.Length > 0) { o.Paragraphs.Add(t); texts.Add(t); }
                    break;
                }
                case "image": if (src.Length > 0) o.ImageAlts.Add(Str(attrs?["alt"])); return;
                case "cover" or "mediaText": if (src.Length > 0) o.ImageAlts.Add(Str(attrs?["alt"])); break;
                case "tableOfContents": o.HasToc = true; return;
                case "button":
                    if (includeLinks && Str(attrs?["href"]) is { Length: > 0 } button) o.Links.Add(new(button, attrs?["rel"]?.ToString()));
                    return;
                case "gallery":
                    foreach (var image in attrs?["images"] as JsonArray ?? [])
                        if (Str(image?["src"]).Length > 0) o.ImageAlts.Add(Str(image?["alt"]));
                    return;
                case "video" or "youtube": if (src.Length > 0) o.Videos++; return;
            }
            if (includeLinks && Str(node["type"]) == "text")
            {
                var mark = (node["marks"] as JsonArray)?.FirstOrDefault(m => Str(m?["type"]) == "link");
                if (Str(mark?["attrs"]?["href"]) is { Length: > 0 } href) o.Links.Add(new(href, mark?["attrs"]?["rel"]?.ToString()));
            }
            foreach (var child in node["content"] as JsonArray ?? []) Walk(child);
        }

        foreach (var block in doc?["blocks"] as JsonArray ?? [])
        {
            switch (Str(block?["type"]))
            {
                case "richtext": Walk(block?["data"]); break;
                case "toc": o.HasToc = true; break;
                case "html":
                {
                    var html = Str(block?["data"]?["html"]);
                    foreach (Match m in HtmlHeading().Matches(html)) o.Headings.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), StripTags(m.Groups[2].Value)));
                    foreach (Match m in HtmlParagraph().Matches(html)) if (StripTags(m.Groups[1].Value) is { Length: > 0 } t) o.Paragraphs.Add(t);
                    if (includeLinks)
                        foreach (Match m in HtmlLink().Matches(html))
                            o.Links.Add(new(m.Groups[1].Value, Rel().Match(m.Value) is { Success: true } rel ? rel.Groups[1].Value : null));
                    foreach (Match m in HtmlImage().Matches(html)) o.ImageAlts.Add(Decode(Alt().Match(m.Value).Groups[1].Value));
                    foreach (Match m in Iframe().Matches(html)) if (Video().IsMatch(m.Groups[1].Value)) o.Videos++;
                    if (HtmlToc().IsMatch(html)) o.HasToc = true;
                    texts.Add(StripTags(html));
                    break;
                }
            }
        }
        o.Text = Space().Replace(string.Join(' ', texts), " ").Trim();
        return o;
    }

    private static bool Includes(string hay, string needle) => needle.Length > 0 && Fold(hay).Contains(Fold(needle), StringComparison.Ordinal);
    private static string SlugFold(string s) => NotSlug().Replace(Fold(s), "-").Trim('-');
    private static double Round(double value) => Math.Floor(value + 0.5); // như Math.round của JavaScript

    public static Result Analyze(Input input)
    {
        var kw = input.Keyword.Trim();
        var ex = Extract(input.Content, input.CountLinks);
        var text = ex.Text;
        var total = WordCount(text);
        var checks = new List<Check>();
        void Add(string id, int weight, string status, params double[] args) => checks.Add(new(id, status, weight, args));
        void Pass(string id, int weight, bool ok, string otherwise, params double[] args) => Add(id, weight, ok ? "pass" : otherwise, args);

        var host = Uri.TryCreate(input.SiteUrl, UriKind.Absolute, out var site) ? site.Authority : "";
        bool External(string href) => Absolute().IsMatch(href)
            && (!Uri.TryCreate(href, UriKind.Absolute, out var u) || !string.Equals(u.Authority, host, StringComparison.OrdinalIgnoreCase));
        var external = ex.Links.Where(l => External(l.Href)).ToList();
        var internalLinks = ex.Links.Where(l => !External(l.Href) && !NotAPage().IsMatch(l.Href)).ToList();

        if (kw.Length == 0) Add("keyword", 10, "fail");
        else
        {
            Pass("kw-title", 8, Includes(input.Title, kw), "fail");
            Pass("kw-description", 6, Includes(input.Description, kw), "fail");
            Pass("kw-url", 5, SlugFold(input.Slug).Contains(SlugFold(kw), StringComparison.Ordinal), "fail");
            var first = string.Join(' ', Word().Matches(text).Take(Math.Max(50, (int)Math.Ceiling(total * 0.1))).Select(m => m.Value));
            Pass("kw-intro", 6, Includes(first, kw), "fail");
            Pass("kw-content", 6, Includes(text, kw), "fail");
        }
        Add("length", 8, total >= 600 ? "pass" : total >= 300 ? "warning" : "fail", total);

        var h1 = ex.Headings.Count(h => h.Level == 1);
        Pass("content-h1", 6, h1 == 0, "fail", h1);
        var skipped = 0;
        var previous = Math.Max(2, ex.Headings.Count > 0 ? ex.Headings[0].Level : 2);
        foreach (var heading in ex.Headings.Skip(1)) { if (heading.Level > previous + 1) skipped++; previous = heading.Level; }
        if (ex.Headings.Count > 0) Pass("heading-order", 2, skipped == 0, "warning", skipped);
        var noAlt = ex.ImageAlts.Count(a => a.Trim().Length == 0);
        if (ex.ImageAlts.Count > 0) Pass("img-alt", 3, noAlt == 0, "warning", noAlt, ex.ImageAlts.Count);

        if (kw.Length > 0)
        {
            Pass("kw-subheading", 4, ex.Headings.Any(h => h.Level is >= 2 and <= 4 && Includes(h.Text, kw)), "warning");
            Pass("kw-alt", 3, ex.ImageAlts.Any(a => Includes(a, kw)), "warning");
            var kwWords = Math.Max(1, WordCount(kw));
            var occurrences = total == 0 ? 0 : Regex.Count(Fold(text), Regex.Escape(Fold(kw)));
            var density = total == 0 ? 0 : Round(occurrences * kwWords * 1000.0 / total) / 10;
            Add("kw-density", 6, density is >= 0.5 and <= 2.5 ? "pass" : density > 2.5 ? "fail" : "warning", density, occurrences);
            if (input.UsedByOther is { } used) Pass("kw-unique", 4, !used, "warning");
        }
        Pass("url-length", 2, input.Slug.Length <= 75, "warning", input.Slug.Length);
        if (input.CountLinks)
        {
            Pass("external-links", 3, external.Count > 0, "warning", external.Count);
            if (external.Count > 0)
                Pass("dofollow", 2, external.Any(l => !(l.Rel ?? "").Contains("nofollow", StringComparison.OrdinalIgnoreCase)), "warning");
            Pass("internal-links", 5, internalLinks.Count > 0, "fail", internalLinks.Count);
        }

        var title = input.Title.Trim();
        if (kw.Length > 0)
        {
            var folded = Fold(title);
            var at = folded.IndexOf(Fold(kw), StringComparison.Ordinal);
            Pass("kw-title-start", 4, at >= 0 && at <= folded.Length / 2.0, "warning");
        }
        var lower = title.ToLowerInvariant();
        Pass("title-sentiment", 2, Sentiment.Any(lower.Contains), "warning");
        Pass("title-power", 3, PowerWords.Any(lower.Contains), "warning");
        Pass("title-number", 2, title.Any(c => c is >= '0' and <= '9'), "warning");
        Add("title-length", 4, title.Length is >= 30 and <= 60 ? "pass" : title.Length == 0 ? "fail" : "warning", title.Length);
        var d = input.Description.Trim().Length;
        Add("description-length", 4, d is >= 120 and <= 160 ? "pass" : d == 0 ? "fail" : "warning", d);

        Pass("toc", 2, ex.HasToc, "warning");
        var longParagraphs = ex.Paragraphs.Count(p => WordCount(p) > 120);
        Pass("short-paragraphs", 3, longParagraphs == 0, "warning", longParagraphs);
        var sentences = SentenceEnd().Split(text).Select(s => s.Trim()).Where(s => WordCount(s) > 0).ToList();
        var longSentences = sentences.Count(s => WordCount(s) > 30);
        var sentenceCount = Math.Max(1, sentences.Count);
        Pass("sentence-length", 2, longSentences / (double)sentenceCount <= 0.25, "warning", Round(longSentences * 100.0 / sentenceCount));
        var media = ex.ImageAlts.Count + ex.Videos;
        Pass("media", 4, media > 0, "warning", media);

        double weights = checks.Sum(c => c.Weight);
        var got = checks.Sum(c => c.Weight * (c.Status == "pass" ? 1.0 : c.Status == "warning" ? 0.5 : 0));
        return new((int)Round(got / weights * 100), checks, total);
    }

    /// <summary>Câu giải thích một tiêu chí chưa đạt (dữ liệu cho trợ lý AI đọc; là cách tính của plugin, không phải của Google).</summary>
    public static string Why(Check c)
    {
        string N(int i) => c.Args.Length > i ? c.Args[i].ToString(CultureInfo.InvariantCulture) : "";
        return c.Id switch
        {
            "keyword" => "Chưa đặt từ khoá chính",
            "kw-title" => "Tiêu đề SEO chưa chứa từ khoá chính",
            "kw-description" => "Mô tả SEO chưa chứa từ khoá chính",
            "kw-url" => "Đường dẫn chưa chứa từ khoá chính",
            "kw-intro" => "Đoạn mở đầu chưa có từ khoá chính",
            "kw-content" => "Nội dung chưa có từ khoá chính",
            "length" => $"Nội dung có {N(0)} từ (bộ chấm mong từ 600)",
            "content-h1" => $"Nội dung có {N(0)} tiêu đề H1 (nên không có)",
            "heading-order" => "Tiêu đề trong bài nhảy cấp",
            "img-alt" => $"{N(0)}/{N(1)} ảnh chưa có chữ thay thế (alt)",
            "kw-subheading" => "Chưa có tiêu đề phụ chứa từ khoá",
            "kw-alt" => "Chưa có ảnh nào có alt chứa từ khoá",
            "kw-density" => $"Mật độ từ khoá {N(0)}% ({N(1)} lần; bộ chấm mong 0,5–2,5%)",
            "kw-unique" => "Từ khoá chính đang được bài khác dùng",
            "url-length" => $"Đường dẫn dài {N(0)} ký tự (tối đa 75)",
            "external-links" => "Chưa có liên kết ra nguồn bên ngoài",
            "dofollow" => "Mọi liên kết ngoài đều nofollow",
            "internal-links" => "Chưa có liên kết tới bài khác trên website",
            "kw-title-start" => "Từ khoá chưa nằm ở nửa đầu tiêu đề",
            "title-sentiment" => "Tiêu đề trung tính (không có từ cảm xúc)",
            "title-power" => "Tiêu đề không có \"từ mạnh\"",
            "title-number" => "Tiêu đề không có con số",
            "title-length" => $"Tiêu đề dài {N(0)} ký tự (bộ chấm mong 30–60)",
            "description-length" => $"Mô tả dài {N(0)} ký tự (bộ chấm mong 120–160)",
            "toc" => "Chưa có mục lục",
            "short-paragraphs" => $"{N(0)} đoạn dài quá 120 từ",
            "sentence-length" => $"{N(0)}% câu dài quá 30 từ",
            "media" => "Chưa có ảnh hoặc video",
            _ => c.Id,
        };
    }
}
