import assert from "node:assert/strict";
import { test } from "node:test";
import { chunks, latest, sitemapPerPage, type Entry } from "../frontend/lib/sitemap-split";
import type { SeoSettings } from "../frontend/lib/settings";

const entry = (group: string, n: number, lastModified?: string): Entry => ({ url: `https://x.test/${group}-${n}`, group, lastModified });

test("sitemaps split per type, post and page first, each part holding at most perPage URLs", () => {
  const entries = [
    ...Array.from({ length: 5 }, (_, i) => entry("category", i)),
    ...Array.from({ length: 450 }, (_, i) => entry("post", i)),
    ...Array.from({ length: 3 }, (_, i) => entry("page", i)),
    entry("product", 1),
  ];
  const parts = chunks(entries, 200);
  assert.deepEqual(parts.map((p) => `${p.group}:${p.page}:${p.entries.length}`), ["post:1:200", "post:2:200", "post:3:50", "page:1:3", "category:1:5", "product:1:1"]);
  assert.equal(parts.flatMap((p) => p.entries).length, entries.length);
});

test("per-page setting is clamped and defaults to 200; latest picks the newest valid date", () => {
  const set = (n: unknown) => ({ sitemap: { perPage: n } }) as unknown as SeoSettings;
  assert.equal(sitemapPerPage(undefined), 200);
  assert.equal(sitemapPerPage(set(10)), 50);
  assert.equal(sitemapPerPage(set(99999)), 5000);
  assert.equal(sitemapPerPage(set("abc")), 200);
  assert.equal(sitemapPerPage(set(300.7)), 300);
  assert.equal(latest([entry("a", 1, "2026-01-01T00:00:00Z"), entry("a", 2, "2026-03-01T00:00:00Z"), entry("a", 3, "oops"), entry("a", 4)]), Date.parse("2026-03-01T00:00:00Z"));
  assert.equal(latest([entry("a", 1)]), undefined);
});
