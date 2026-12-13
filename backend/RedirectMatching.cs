using System.Text.RegularExpressions;

namespace EcomcxSeo;

internal sealed record RedirectRule(long Id, IReadOnlyList<(RedirectSource Source, Regex? Regex)> Sources, string Target, int Type)
{
    public bool Gone => Type is 410 or 451;
}

/// <summary>
/// Active rules with lookup tables, so a request checks only the exact and prefix rules that can match its path
/// (plus contains/end/regex rules, which still need a scan). Rule order (by id) still decides which one wins.
/// </summary>
internal sealed class RuleIndex : IReadOnlyList<RedirectRule>
{
    private readonly IReadOnlyList<RedirectRule> _rules;
    private readonly Dictionary<string, List<int>> _exact = new(StringComparer.Ordinal), _exactCi = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _prefix = new(StringComparer.Ordinal), _prefixCi = new(StringComparer.OrdinalIgnoreCase);
    private readonly int[] _prefixLengths;
    private readonly int[] _scan;

    public RuleIndex(IReadOnlyList<RedirectRule> rules)
    {
        _rules = rules;
        var scan = new List<int>();
        var lengths = new SortedSet<int>();
        for (var i = 0; i < rules.Count; i++)
        {
            var needsScan = false;
            foreach (var (source, _) in rules[i].Sources)
            {
                switch (source.Comparison)
                {
                    case "exact": Add(source.IgnoreCase ? _exactCi : _exact, source.Pattern, i); break;
                    case "start": Add(source.IgnoreCase ? _prefixCi : _prefix, source.Pattern, i); lengths.Add(source.Pattern.Length); break;
                    default: needsScan = true; break;
                }
            }
            if (needsScan) scan.Add(i);
        }
        _prefixLengths = [.. lengths];
        _scan = [.. scan];
    }

    private static void Add(Dictionary<string, List<int>> map, string key, int index)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        if (list.Count == 0 || list[^1] != index) list.Add(index);
    }

    /// <summary>Rules that may match <paramref name="path"/>, in rule order.</summary>
    public IEnumerable<RedirectRule> Candidates(string path)
    {
        var hits = new SortedSet<int>(_scan);
        if (_exact.TryGetValue(path, out var a)) hits.UnionWith(a);
        if (_exactCi.TryGetValue(path, out var b)) hits.UnionWith(b);
        foreach (var length in _prefixLengths)
        {
            if (length > path.Length) break;
            var head = path[..length];
            if (_prefix.TryGetValue(head, out var c)) hits.UnionWith(c);
            if (_prefixCi.TryGetValue(head, out var d)) hits.UnionWith(d);
        }
        return hits.Select(i => _rules[i]).ToList(); // không dùng yield: trình biên dịch sinh Environment.CurrentManagedThreadId, bộ quét chặn
    }

    public RedirectRule this[int index] => _rules[index];
    public int Count => _rules.Count;
    public IEnumerator<RedirectRule> GetEnumerator() => _rules.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class RedirectMatching
{
    public static RedirectRule Compile(long id, IEnumerable<RedirectSource> sources, string target, int type) =>
        new(id, sources.Select(s => (s, s.Comparison == "regex" ? CompileRegex(s.Pattern, s.IgnoreCase) : null)).ToList(), target, type);

    public static Regex? CompileRegex(string pattern, bool ignoreCase)
    {
        try
        {
            return new Regex(pattern.Trim(), (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(50));
        }
        catch (ArgumentException) { return null; }
    }

    public static bool IsTarget(string target)
    {
        if (target.Length == 0 || target.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\')) return false;
        if (target[0] == '/') return target.Length == 1 || target[1] != '/';
        return WebUri(target) is not null;
    }

    public static Uri? WebUri(string? value) =>
        value is not null && (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri : null;

    public static bool SameOrigin(Uri a, Uri b) =>
        a.Scheme == b.Scheme && a.IdnHost.Equals(b.IdnHost, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;

    private static bool IsLocal(string target, Uri? site) =>
        target.StartsWith('/') || (site is not null && WebUri(target) is { } url && SameOrigin(site, url));

    public static string Normalize(string value)
    {
        var path = value.Trim();
        if (WebUri(path) is { } url) path = url.AbsolutePath;
        path = path.Split('?', '#')[0];
        if (!path.StartsWith('/')) path = "/" + path;
        // Use a fixed authority so dot segments normalize without treating a path as a host.
        if (Uri.TryCreate("https://seo.invalid" + path, UriKind.Absolute, out var normalized)) path = normalized.AbsolutePath;
        return Uri.UnescapeDataString(path).TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : "/";
    }

    // An empty result is valid for terminal rules. A null result is a source mismatch.
    private static string? TargetFor(RedirectRule rule, string path)
    {
        foreach (var (source, regex) in rule.Sources)
        {
            var comparison = source.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (source.Comparison switch
                {
                    "exact" => path.Equals(source.Pattern, comparison),
                    "start" => path.StartsWith(source.Pattern, comparison),
                    "contains" => path.Contains(source.Pattern, comparison),
                    "end" => path.EndsWith(source.Pattern, comparison),
                    _ => false,
                })
                return rule.Gone ? "" : rule.Target;

            if (regex is null) continue;
            try
            {
                var match = regex.Match(path);
                if (match.Success) return rule.Gone ? "" : match.Result(rule.Target);
            }
            catch (Exception e) when (e is RegexMatchTimeoutException or ArgumentException) { }
        }
        return null;
    }

    private static (RedirectRule Rule, string Target)? Match(IReadOnlyList<RedirectRule> rules, string path)
    {
        foreach (var rule in rules is RuleIndex index ? index.Candidates(path) : rules)
            if (TargetFor(rule, path) is { } target && (rule.Gone || IsTarget(target)))
                return (rule, target);
        return null;
    }

    public static (RedirectRule Rule, string Target)? Resolve(IReadOnlyList<RedirectRule> rules, string rawPath, Uri? site)
    {
        var path = Normalize(rawPath);
        var first = Match(rules, path);
        return first is { } match && Loops(rules, site, path, match.Rule, match.Target) ? null : first;
    }

    public static bool WouldLoop(RedirectRule candidate, IReadOnlyList<RedirectRule> active, Uri? site)
    {
        if (candidate.Gone) return false;
        var rules = active.Where(r => r.Id != candidate.Id).Append(candidate).OrderBy(r => r.Id).ToArray();
        var paths = candidate.Sources.Where(s => s.Regex is null).Select(s => s.Source.Pattern);
        if (IsLocal(candidate.Target, site)) paths = paths.Append(Normalize(candidate.Target));
        if (candidate.Sources.Any(s => s.Regex is not null))
        {
            // Literal destinations and representative capture values catch common regex cycles
            // at write time. Resolution checks actual captures on every request.
            paths = paths.Concat(rules.Where(r => !r.Gone && IsLocal(r.Target, site)).Select(r => Normalize(r.Target)))
                .Concat(CaptureExamples(candidate, site));
        }
        return paths.Distinct(StringComparer.Ordinal).Any(path =>
            TargetFor(candidate, path) is { } target && IsTarget(target) && Loops(rules, site, path, candidate, target));
    }

    private static IEnumerable<string> CaptureExamples(RedirectRule rule, Uri? site)
    {
        if (!rule.Target.Contains('$') || !IsLocal(rule.Target, site)) return [];
        var samples = rule.Sources.Where(s => s.Regex is not null)
            .SelectMany(s => Regex.Matches(s.Source.Pattern, @"[a-zA-Z0-9][a-zA-Z0-9_-]*").Select(m => m.Value))
            .Concat(["a", "old", "1", "123", "A", ""]).Distinct().Take(32);
        return samples.Select(sample => Normalize(Regex.Replace(rule.Target, @"\$(?:\d+|\{\w+\}|&)", _ => sample))).ToList();
    }

    private static bool Loops(IReadOnlyList<RedirectRule> rules, Uri? site, string path, RedirectRule rule, string target)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { path };
        for (var hops = 0; hops <= 20; hops++)
        {
            if (rule.Gone || !IsLocal(target, site)) return false;
            path = Normalize(target);
            if (!visited.Add(path) || TargetFor(rule, path) is not null) return true;
            if (Match(rules, path) is not { } next) return false;
            (rule, target) = next;
        }
        return true;
    }

    public static string KeepQuery(string target, IEnumerable<KeyValuePair<string, string>> query)
    {
        var hash = target.IndexOf('#');
        var address = hash < 0 ? target : target[..hash];
        var fragment = hash < 0 ? "" : target[hash..];
        var question = address.IndexOf('?');
        var keys = question < 0 ? [] : address[(question + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => Uri.UnescapeDataString(pair.Split('=', 2)[0].Replace('+', ' '))).ToHashSet(StringComparer.Ordinal);
        var added = string.Join("&", query.Where(pair => !keys.Contains(pair.Key))
            .Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        if (added.Length == 0) return target;
        var separator = question < 0 ? "?" : address.EndsWith('?') || address.EndsWith('&') ? "" : "&";
        return address + separator + added + fragment;
    }
}
