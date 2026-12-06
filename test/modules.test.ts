import assert from "node:assert/strict";
import { test } from "node:test";
import { analyze } from "../frontend/lib/analysis";
import { buildGraph, type GraphInput } from "../frontend/lib/schema";
import { analyticsTags, type SeoSettings } from "../frontend/lib/settings";

test("turning Analytics off blocks both tag providers even with saved IDs", () => {
  const settings = { modules: { analytics: false }, analytics: { ga4: "G-ABCDEF", gtm: "GTM-ABCDEF" } } as SeoSettings;
  assert.equal(analyticsTags(settings), null);
  settings.modules.analytics = true;
  assert.deepEqual(analyticsTags(settings), { ga: "G-ABCDEF", gtm: "GTM-ABCDEF" });
});

test("Link Counter off skips link checks and counts while keeping other analysis", () => {
  const input = {
    keyword: "", title: "Guide", description: "", slug: "guide", siteUrl: "https://shop.example",
    content: { blocks: [{ type: "html", data: { html: '<a href="/local">local link</a> <a href="https://other.example">external link</a>' } }] },
  };
  assert.deepEqual(analyze(input).links, { internal: 1, external: 1 });
  const off = analyze({ ...input, countLinks: false });
  assert.deepEqual(off.links, { internal: 0, external: 0 });
  assert.ok(off.wordCount > 0);
  assert.ok(!off.checks.some((c) => ["external-links", "internal-links", "dofollow"].includes(c.id)));
});

test("a saved disableDefaultSchema flag suppresses Article in the public graph", () => {
  const base = "https://shop.example";
  const settings = { modules: {}, knowledgeGraph: {}, social: {}, titles: {} } as SeoSettings;
  const input: GraphInput = {
    base, settings, site: { title: "Shop" }, kind: "single", url: base + "/guide", title: "Guide", crumbs: [],
    vars: { site: { title: "Shop" } },
    post: { id: 1, title: "Guide", type: "post", link: "/guide", categories: [], tags: [], seo: {} },
  };
  assert.ok(buildGraph(input)?.["@graph"].some((node: { "@type": string }) => node["@type"] === "Article"));
  input.post!.seo.disableDefaultSchema = true;
  assert.ok(!buildGraph(input)?.["@graph"].some((node: { "@type": string }) => node["@type"] === "Article"));
  settings.schema = { templates: [{ id: "template", name: "Article template", type: "Article", conditions: [{ kind: "all" }], data: {} }] };
  assert.ok(buildGraph(input)?.["@graph"].some((node: { "@type": string }) => node["@type"] === "Article"));
});
