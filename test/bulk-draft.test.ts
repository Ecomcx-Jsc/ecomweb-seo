import assert from "node:assert/strict";
import { test } from "node:test";
import { aiChangeBase, bulkUpdate, remainingBulkEdit } from "../admin/src/bulk-draft";
import { isConflict } from "../admin/src/settings-draft";
import { META_KEY } from "../frontend/lib/settings";

test("bulk sends the version from the draft base and keeps other SEO fields", () => {
  const base = { updatedAt: "2026-12-06T05:30:00Z", meta: { [META_KEY]: { canonical: "/article", robots: { nofollow: true } } } };
  assert.deepEqual(bulkUpdate(base, { description: " edited ", noindex: false }), {
    baseUpdatedAt: base.updatedAt,
    meta: { [META_KEY]: { canonical: "/article", description: "edited", robots: { nofollow: true, noindex: false } } },
  });
  assert.deepEqual(aiChangeBase(base), { updatedAt: base.updatedAt, fields: { meta: base.meta } });
});

test("after saving, only edits made during the request remain pending", () => {
  assert.deepEqual(remainingBulkEdit({ title: "First", noindex: true }, { title: "Second", noindex: true, keywords: "keyword" }),
    { title: "Second", keywords: "keyword" });
  assert.equal(isConflict(Object.assign(new Error("Conflict"), { status: 409 })), true);
  assert.equal(isConflict(Object.assign(new Error("Unavailable"), { status: 503 })), false);
});
