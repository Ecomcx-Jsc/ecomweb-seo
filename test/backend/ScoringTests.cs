using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace EcomcxSeo.Tests;

/// <summary>Cùng ca kiểm với test/scoring-parity.test.ts: điểm máy chủ phải khớp điểm trong trình soạn.</summary>
public class ScoringTests
{
    private static string Fixtures([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "fixtures", "scoring.json");

    [Fact]
    public void ServerScoresExactlyLikeTheEditor()
    {
        foreach (var item in JsonNode.Parse(File.ReadAllText(Fixtures()))!.AsArray())
        {
            var name = item!["name"]!.GetValue<string>();
            var input = item["input"]!;
            string S(string key) => input[key]?.GetValue<string>() ?? "";
            var result = Scoring.Analyze(new(S("keyword"), S("title"), S("description"), S("slug"), input["content"], S("siteUrl"),
                input["usedByOther"]?.GetValue<bool>(), input["countLinks"]?.GetValue<bool>() ?? true));
            var expected = item["expected"]!;
            var actual = new JsonObject
            {
                ["score"] = result.Score,
                ["wordCount"] = result.WordCount,
                ["checks"] = new JsonArray([.. result.Checks.Select(c => (JsonNode)new JsonArray(
                    [c.Id, c.Status, c.Weight, .. c.Args.Select(a => (JsonNode)a)]))]),
            };
            Assert.True(JsonNode.DeepEquals(expected, actual), $"{name}: {actual.ToJsonString()} ≠ {expected.ToJsonString()}");
        }
    }
}
