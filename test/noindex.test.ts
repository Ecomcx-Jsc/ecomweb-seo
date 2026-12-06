import assert from "node:assert/strict";
import { test } from "node:test";
import { inSitemap, postNoindex, type SeoSettings } from "../frontend/lib/settings";

const settings = (patch: any = {}) => ({
  general: { robots: { noindex: false }, noindexPasswordProtected: true },
  titles: { postTypes: {} }, sitemap: { postTypes: {}, excludePosts: [] }, ...patch,
}) as unknown as SeoSettings;
const post = (patch: any = {}) => ({ id: 7, type: "post", link: "/hello", extra: { ecxSeo: {} }, ...patch });

test("noindex follows post robots, then type robots, then site robots", () => {
  const s = settings({ general: { robots: { noindex: true } } });
  assert.equal(postNoindex(s, post()), true);
  assert.equal(postNoindex(s, post({ extra: { ecxSeo: { robots: { noindex: false } } } })), false);
  const typed = settings({ titles: { postTypes: { product: { robots: { noindex: true } } } } });
  assert.equal(postNoindex(typed, post({ type: "product" })), true);
  assert.equal(postNoindex(typed, post({ type: "product", extra: { ecxSeo: { robots: { nofollow: true } } } })), true);
});

test("a noindexed type and password-protected posts stay out even when the post says index", () => {
  const index = { extra: { ecxSeo: { robots: { noindex: false } } } };
  assert.equal(postNoindex(settings({ titles: { postTypes: { post: { noindex: true } } } }), post(index)), true);
  assert.equal(postNoindex(settings(), post({ ...index, passwordProtected: true })), true);
  assert.equal(postNoindex(settings({ general: { noindexPasswordProtected: false } }), post({ passwordProtected: true })), false);
});

test("sitemaps also drop excluded posts, disabled types and canonicals pointing elsewhere", () => {
  assert.equal(inSitemap(settings(), post()), true);
  assert.equal(inSitemap(settings({ sitemap: { excludePosts: ["7"], postTypes: {} } }), post()), false);
  assert.equal(inSitemap(settings({ sitemap: { excludePosts: [], postTypes: { post: false } } }), post()), false);
  assert.equal(inSitemap(settings(), post({ extra: { ecxSeo: { canonical: "https://example.com/other" } } })), false);
  assert.equal(inSitemap(settings(), post({ extra: { ecxSeo: { canonical: "https://example.com/Hello/" } } })), true);
});
