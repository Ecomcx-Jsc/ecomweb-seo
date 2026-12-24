import assert from "node:assert/strict";
import { test } from "node:test";
import { fillAll, type FillOptions, type FillProgress } from "../admin/src/bulk-fill";

type Row = { id: number; missing: boolean };

/** 130 bài trên 6 trang, bài chẵn còn thiếu. */
function setup(over: Partial<FillOptions<Row, string>> = {}) {
  const all = Array.from({ length: 130 }, (_, i) => ({ id: i + 1, missing: (i + 1) % 2 === 0 }));
  const saved: string[][] = [];
  const seen: FillProgress[] = [];
  const options: FillOptions<Row, string> = {
    page: async (page) => ({ items: all.slice((page - 1) * 25, page * 25), totalPages: 6 }),
    needs: (row) => row.missing,
    fill: async (row) => `item-${row.id}`,
    save: async (items) => { saved.push(items); },
    progress: (p) => seen.push(p),
    stopped: () => false,
    batch: 20,
    ...over,
  };
  return { options, saved, seen };
}

test("chạy trên mọi trang kết quả, lưu theo lô", async () => {
  const { options, saved, seen } = setup();
  const end = await fillAll(options);
  assert.equal(end.total, 65);
  assert.equal(end.done, 65);
  assert.equal(end.proposed, 65);
  assert.deepEqual(saved.map((b) => b.length), [20, 20, 20, 5]);
  assert.equal(saved.flat().at(-1), "item-130");
  assert.equal(seen[0].total, 65);
  assert.equal(end.stopped, false);
});

test("bấm dừng: không viết thêm, phần đã viết vẫn được lưu để duyệt", async () => {
  let written = 0;
  const { options, saved } = setup({ stopped: () => written >= 23, fill: async (row) => { written++; return `item-${row.id}`; } });
  const end = await fillAll(options);
  assert.equal(written, 23);
  assert.equal(end.stopped, true);
  assert.deepEqual(saved.map((b) => b.length), [20, 3]);
});

test("một bài lỗi thì bỏ qua bài đó; lỗi liên tiếp thì dừng và báo", async () => {
  const one = setup({ fill: async (row) => { if (row.id === 4) throw new Error("x"); return row.id === 6 ? null : "ok"; } });
  const end = await fillAll(one.options);
  assert.equal(end.failed, 1);
  assert.equal(end.proposed, 63);
  assert.equal(end.done, 65);

  let calls = 0;
  const all = setup({ fill: async () => { if (++calls > 2) throw new Error("hết hạn mức"); return "ok"; } });
  const halted = await fillAll(all.options);
  assert.equal(calls, 5);
  assert.equal(halted.error, "hết hạn mức");
  assert.deepEqual(all.saved, [["ok", "ok"]]);
});
