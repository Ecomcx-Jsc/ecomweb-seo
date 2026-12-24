import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { test } from "node:test";

const locales = ["vi", "en"].map((l) => JSON.parse(readFileSync(`locales/${l}.json`, "utf8")) as Record<string, string>);
const files = readdirSync("backend").filter((f) => /^Ai.*\.cs$/.test(f));
const code = files.map((f) => readFileSync(`backend/${f}`, "utf8")).join("\n");

test("mọi chữ của việc AI có đủ tiếng Việt và tiếng Anh", () => {
  const keys = [...code.matchAll(/"ecomcx-seo:(ai\.[a-z0-9_]+)"/g)].map((m) => m[1]);
  assert.ok(keys.length > 20);
  for (const key of keys) for (const messages of locales) assert.ok(messages[key], key);
});

test("chữ cho người dùng không lộ mã trường", () => {
  for (const messages of locales)
    for (const [key, value] of Object.entries(messages))
      if (key.startsWith("ai.") && !key.startsWith("ai.action_")) assert.doesNotMatch(value, /noindex|ecxSeo|_ecx|focusKeywords|postId/i, key);
});

test("mã C# của việc AI không viết sẵn câu tiếng Việt", () => {
  for (const file of files) {
    const source = readFileSync(`backend/${file}`, "utf8").replace(/^\s*\/\/.*$/gm, "").replace(/(^|[;{})])\s*\/\/.*$/gm, "$1");
    for (const [literal] of source.matchAll(/"(?:[^"\\\n]|\\.)*"/g))
      assert.doesNotMatch(literal, /[ăâđêôơưàảãáạèẻẽéẹìỉĩíịòỏõóọùủũúụỳỷỹýỵầẩẫấậằẳẵắặềểễếệồổỗốộờởỡớợừửữứự]/i, `${file}: ${literal}`);
  }
});

test("mỗi loại vấn đề SEO có nhãn dễ hiểu", () => {
  const codes = readFileSync("backend/AiAudit.cs", "utf8").match(/Codes\s*=\s*\[([\s\S]*?)\];/)![1];
  for (const [, code] of codes.matchAll(/"([a-z_]+)"/g)) for (const messages of locales) assert.ok(messages[`ai.issue_${code}`], code);
});
