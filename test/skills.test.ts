// Skill đi kèm plugin phải đọc được bằng quy tắc của core (Ai/SkillDocument.cs) và có nguồn kiểm chứng được.
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { test } from "node:test";

const files = readdirSync("skills").filter((f) => f.endsWith(".md")).sort();
const read = (f: string) => readFileSync(`skills/${f}`, "utf8").replace(/\r\n/g, "\n");
const ALLOWED_HOSTS = ["developers.google.com", "web.dev", "schema.org", "www.bing.com"];

function parse(text: string) {
  assert.ok(text.startsWith("---\n"), "thiếu frontmatter");
  const end = text.indexOf("\n---\n", 4);
  assert.ok(end > 0, "frontmatter không đóng");
  const fields = new Map<string, string>();
  for (const line of text.slice(4, end).split("\n")) {
    const match = /^([a-z]+): (.+)$/.exec(line);
    assert.ok(match, `dòng frontmatter lạ: ${line}`);
    const raw = match[2];
    // Giá trị có ": " phải đặt trong ngoặc kép, nếu không YAML của core bỏ cả skill.
    if (!raw.startsWith('"')) assert.ok(!raw.includes(": ") && !raw.includes(" #"), `cần ngoặc kép: ${line}`);
    fields.set(match[1], raw.startsWith('"') ? JSON.parse(raw) : raw);
  }
  return { fields, body: text.slice(end + 5).trim() };
}

test("đủ bộ skill theo việc", () => {
  assert.deepEqual(files, [
    "seo-content-refresh.md", "seo-ecommerce.md", "seo-internal-links.md", "seo-keyword-research.md",
    "seo-local.md", "seo-multilingual.md", "seo-structured-data.md", "seo-technical.md",
    "seo-url-migration.md", "seo-writing.md",
  ]);
  assert.ok(files.length <= 50);
});

for (const file of files) {
  test(`${file}: core đọc được`, () => {
    const text = read(file);
    assert.ok(text.length <= 20_000, `dài ${text.length} ký tự`);
    assert.ok(Buffer.byteLength(text) <= 64 * 1024);
    const { fields, body } = parse(text);
    const name = fields.get("name") ?? "";
    assert.match(name, /^[a-z0-9]+(?:-[a-z0-9]+)*$/);
    assert.ok(name.length <= 64);
    assert.equal(name, file.slice(0, -3));
    const description = fields.get("description") ?? "";
    assert.ok(description.length >= 1 && description.length <= 1024);
    assert.ok(body.length > 0);
  });

  test(`${file}: ghi nguồn và ngày đọc, đúng tên miền`, () => {
    const { body } = parse(read(file));
    const at = body.indexOf("\n## Nguồn (đọc ngày ");
    assert.ok(at > 0, "thiếu mục Nguồn");
    assert.match(body.slice(at), /^\n## Nguồn \(đọc ngày \d{4}-\d{2}-\d{2}\)\n/);
    const sources = body.slice(at).match(/https?:\/\/[^\s)<>]+/g) ?? [];
    assert.ok(sources.length > 0, "mục Nguồn không có địa chỉ");
    for (const url of body.match(/https?:\/\/[^\s)<>`"]+/g) ?? []) {
      const parsed = new URL(url);
      assert.equal(parsed.protocol, "https:", url);
      assert.ok(ALLOWED_HOSTS.includes(parsed.hostname), `tên miền ngoài danh sách: ${url}`);
    }
    for (const label of ["[Google]", "[Kinh nghiệm]"]) assert.ok(body.includes(label), `thiếu nhãn ${label}`);
  });
}

test("chỉ skill viết bài được gắn sẵn vào lời nhắc", () => {
  const attached = files.filter((f) => parse(read(f)).fields.has("slots"));
  assert.deepEqual(attached, ["seo-writing.md"]);
  assert.ok(read("seo-writing.md").length <= 6_000, "skill gắn sẵn phải gọn");
});
