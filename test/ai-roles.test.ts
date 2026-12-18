import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
// @ts-ignore: validate-ai.mjs nằm ở repo SDK
import { aiRules } from "/Volumes/SSD-1/Code/ecomweb/sdk/.worktrees/ai64b/packages/create-ecomweb/lib/validate-ai.mjs";

const manifest = JSON.parse(readFileSync("plugin.json", "utf8"));

test("validate-ai: plugin.json 0 đỏ", () => {
  const { errors, warnings } = aiRules(manifest);
  assert.deepEqual(errors, []);
  assert.deepEqual(warnings, []);
});
