import assert from "node:assert/strict";
import { test } from "node:test";
import { rebaseSettings, settingsPatch, type AdminSeoSettings } from "../admin/src/settings-draft";

function initial(): AdminSeoSettings {
  return {
    _version: "v1",
    _redirectStatusCodes: { 301: 308 },
    general: { separator: "-" },
    sitemap: { taxonomies: { post_tag: false } },
    titles: { postTypes: { post: { noindex: true, title: "%title%" } } },
  } as AdminSeoSettings;
}

test("settings save sends only changed keys and distinguishes false from a reset", () => {
  const before = initial();
  const after = structuredClone(before);
  after.titles.postTypes.post.noindex = false;
  after.sitemap.taxonomies.category = false;
  assert.deepEqual(settingsPatch(before, after), {
    titles: { postTypes: { post: { noindex: false } } },
    sitemap: { taxonomies: { category: false } },
  });
  const reset = structuredClone(after);
  reset.titles.postTypes.post.noindex = null;
  assert.deepEqual(settingsPatch(after, reset), { titles: { postTypes: { post: { noindex: null } } } });
});

test("save response preserves edits typed while saving and keeps the server version", () => {
  const submitted = initial();
  submitted.general.separator = "|";
  const draft = structuredClone(submitted);
  draft.titles.postTypes.post.title = "%title% %sep% %sitename%";
  const saved = structuredClone(submitted);
  saved._version = "v2";
  saved.sitemap.taxonomies.category = false;
  const rebased = rebaseSettings(saved, submitted, draft);
  assert.equal(rebased._version, "v2");
  assert.equal(rebased.general.separator, "|");
  assert.equal(rebased.sitemap.taxonomies.category, false);
  assert.deepEqual(settingsPatch(saved, rebased), { titles: { postTypes: { post: { title: "%title% %sep% %sitename%" } } } });
});

test("a conflict keeps the entire draft patch when loading the new server copy", () => {
  const before = initial();
  const draft = structuredClone(before);
  draft.general.separator = "|";
  const latest = structuredClone(before);
  latest._version = "v2";
  latest.sitemap.taxonomies.category = false;
  const rebased = rebaseSettings(latest, before, draft);
  assert.deepEqual(settingsPatch(latest, rebased), { general: { separator: "|" } });
});
