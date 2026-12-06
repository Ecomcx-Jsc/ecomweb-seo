import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";

test("the sitemap stylesheet keeps '<' escaped inside attributes (strict XML parsers reject it)", () => {
  const source = readFileSync("frontend/routes.ts", "utf8");
  const xsl = source.slice(source.indexOf("const XSL = `"));
  const attributes = [...xsl.matchAll(/="([^"]*)"/g)].map((m) => m[1]);
  assert.ok(attributes.length > 10);
  assert.deepEqual(attributes.filter((value) => value.includes("<")), []);
});
