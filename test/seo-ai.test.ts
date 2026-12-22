import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";

const source = readFileSync("admin/src/seo-ai.ts", "utf8");
const vi = JSON.parse(readFileSync("locales/vi.json", "utf8")) as Record<string, string>;
test("mọi nhãn ô SEO đưa cho AI có trong bản dịch", () => {
  for (const [, key] of source.matchAll(/\bt\("([^"]+)"\)/g)) assert.ok(vi[key], key);
});
test("độ dài đưa cho AI khớp bộ chấm điểm", () => {
  const score = readFileSync("frontend/lib/analysis.ts", "utf8");
  assert.match(score, /title\.length >= 30 && title\.length <= 60/); assert.match(source, /bestMin: 30, bestMax: 60/);
  assert.match(score, /d >= 120 && d <= 160/); assert.match(source, /bestMin: 120, bestMax: 160/);
});
