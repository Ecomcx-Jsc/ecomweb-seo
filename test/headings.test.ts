import assert from "node:assert/strict";
import { test } from "node:test";
import { anchorHeadings } from "../frontend/lib/text";

const h = (text: string, attrs: Record<string, unknown> = {}) => ({ type: "heading", attrs: { level: 2, ...attrs }, content: [{ type: "text", text }] });

test("identical headings get distinct anchors in document order and editor anchors win", () => {
  const blocks = [
    { type: "richtext", data: { type: "doc", content: [h("Giới thiệu"), h("Giá"), h("Giới thiệu")] } },
    { type: "html", data: { html: "<h2>Giá</h2>" } },
    { type: "richtext", data: { type: "doc", content: [h("Giá"), h("Khác", { anchor: "gia-2" })] } },
  ];
  const { blocks: out, headings } = anchorHeadings(blocks);
  assert.deepEqual(headings.map((x) => x.id), ["gioi-thieu", "gia", "gioi-thieu-2", "gia-3", "gia-2"]);
  assert.equal((out[0].data as any).content[2].attrs.anchor, "gioi-thieu-2");
  assert.equal((blocks[0].data as any).content[2].attrs.anchor, undefined);
  assert.equal(out[1], blocks[1]);
});
