import assert from "node:assert/strict";
import { test } from "node:test";

test("the four wide SEO pages register with the host layout enabled", async () => {
  const pages: Array<{ path: string; width?: string; fullscreen?: boolean }> = [];
  const runtime = globalThis as typeof globalThis & { __CMS_ADMIN__?: unknown };
  runtime.__CMS_ADMIN__ = {
    i18n: {},
    registerPage: (page: (typeof pages)[number]) => pages.push(page),
    registerMetaBox: () => {},
    registerDashboardWidget: () => {},
    registerPostListColumn: () => {},
    registerPostRowAction: () => {},
    registerPostBulkAction: () => {},
    registerTermMetaBox: () => {},
  };
  try {
    await import("../admin/src/index");
    const wide = pages.filter((page) => page.width === "wide");
    assert.deepEqual(wide.map((page) => page.path), ["/ecx-seo/redirects", "/ecx-seo/404", "/ecx-seo/analysis", "/ecx-seo/bulk"]);
    assert.ok(pages.every((page) => !page.fullscreen));
  } finally {
    delete runtime.__CMS_ADMIN__;
  }
});
