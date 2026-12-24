// Ca chung với test/backend/ScoringTests.cs: máy chủ (Scoring.cs) phải chấm giống trình soạn.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { analyze } from "../frontend/lib/analysis";

const cases = JSON.parse(readFileSync("test/fixtures/scoring.json", "utf8"));

for (const c of cases) {
  test(`chấm điểm "${c.name}" đúng như ca chung`, () => {
    const r = analyze(c.input);
    assert.deepEqual(
      { score: r.score, wordCount: r.wordCount, checks: r.checks.map((x) => [x.id, x.status, x.weight, ...(x.args ?? [])]) },
      c.expected);
  });
}
