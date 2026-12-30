import { useState } from "react";
import { AiIcon, Button, Field, Input, navigate, notify, registerDashboardWidget, registerEditorSidebar, registerMetaBox, registerPage, registerPostBulkAction, registerPostListColumn, registerPostRowAction, registerTermMetaBox, type MetaBoxProps, type TermMetaBoxProps, useAi, useApi, Row as FlexRow, Stack, Badge } from "@ecomcx/ecomweb-admin-sdk";
import { META_KEY, type PostSeo } from "../../frontend/lib/settings";
import { registerCoreSlots } from "./core-slots";
import { AnalysisPage } from "./pages/analysis";
import { BulkPage } from "./pages/bulk";
import { DashboardPage } from "./pages/dashboard";
import { NotFoundPage } from "./pages/notfound";
import { RedirectsPage } from "./pages/redirects";
import { SchemaPage } from "./pages/schema";
import { SettingsPage } from "./pages/settings";
import { SitemapPage } from "./pages/sitemap";
import { TitlesPage } from "./pages/titles";
import { ToolsPage } from "./pages/tools";
import { seoArticleAi } from "./seo-ai";
import { SeoBox } from "./seo-box";
import { API, Counter, ImageField, RobotsField, SEO_AI, ScoreBadge, TemplateInput, publicTypesParam, useContentTypes } from "./ui";
import "./seo.css";
import { t } from "./i18n";

// ------------------------------------------------------------------ trang quản trị (khớp menu khai báo ở backend)
// Older hosts ignore width and keep the default page layout.
const widePage = { width: "wide" } as const;

registerCoreSlots();
registerPage({ path: "/ecx-seo", title: "SEO", component: DashboardPage });
registerPage({ path: "/ecx-seo/titles", title: t("app.titles_meta"), component: TitlesPage });
registerPage({ path: "/ecx-seo/settings", title: t("app.general_settings"), component: SettingsPage });
registerPage({ path: "/ecx-seo/sitemap", title: "Sitemap", component: SitemapPage });
registerPage({ path: "/ecx-seo/schema", title: "Schema", component: SchemaPage });
registerPage({ path: "/ecx-seo/redirects", title: t("app.redirects"), component: RedirectsPage, ...widePage });
registerPage({ path: "/ecx-seo/404", title: t("app.404_monitor"), component: NotFoundPage, ...widePage });
registerPage({ path: "/ecx-seo/analysis", title: t("app.analysis"), component: AnalysisPage, ...widePage });
registerPage({ path: "/ecx-seo/bulk", title: t("app.bulk_edit"), component: BulkPage, ...widePage });
registerPage({ path: "/ecx-seo/tools", title: t("app.tools"), component: ToolsPage });

// ------------------------------------------------------------------ trình soạn bài
// Sidebar riêng + nút điểm trên thanh hành động (như Rank Math); CMS cũ chưa có sidebar plugin thì dùng hộp meta dưới nội dung.
// Điểm hiện trên nút đọc từ meta — SeoBox luôn được giữ mount nên vẫn chấm và lưu điểm khi sidebar đang đóng.
function SeoHeaderItem({ meta, active, toggle }: MetaBoxProps & { active: boolean; toggle(): void }) {
  const seo: PostSeo = meta[META_KEY] ?? {};
  return (
    <button type="button" className={`ecx-header-item${active ? " active" : ""}`} aria-pressed={active} onClick={toggle}>
      <ScoreBadge score={seo.score} size="sm" />SEO
    </button>
  );
}
// Ô SEO cho AI của trình soạn; CMS cũ bỏ qua khoá này
const articleAi = { ai: seoArticleAi } as object;
if ((globalThis as any).__CMS_ADMIN__?.registerEditorSidebar)
  registerEditorSidebar({ id: "ecx-seo", capability: "ecx_seo_edit", title: "SEO", priority: 20, headerItem: SeoHeaderItem, component: SeoBox, ...articleAi });
else registerMetaBox({ id: "ecx-seo", capability: "ecx_seo_edit", title: "SEO", context: "main", priority: 20, component: SeoBox, ...articleAi });

// ------------------------------------------------------------------ danh sách bài: điểm + từ khoá
registerPostListColumn({
  id: "ecx-seo", capability: "ecx_seo_edit", title: "SEO", metaKeys: [META_KEY], width: 150,
  component: ({ row }) => {
    const seo = (row.meta?.[META_KEY] ?? {}) as PostSeo;
    const kw = seo.focusKeywords?.[0];
    return (
      <div className="ecx-col">
        <ScoreBadge score={seo.score} size="sm" />
        <span className="ecx-muted ecx-trunc" style={{ maxWidth: 110 }} title={kw ?? ""}>{kw ?? t("app.no_keyword_yet")}</span>
        {seo.robots?.noindex && <Badge tone="red" size="sm">noindex</Badge>}
      </div>
    );
  },
});

// Chọn bài trên danh sách rồi điền SEO còn thiếu: mở trang sửa hàng loạt đúng các bài đó (AI bật thì tự đề xuất, vẫn chờ Áp dụng)
const fillPath = (ids: Array<number | string>) => `/ecx-seo/bulk?ids=${ids.slice(0, 100).join(",")}`;
registerPostBulkAction({ id: "ecx-seo-fill", capability: "ecx_seo_edit", title: t("app.fill_missing_seo"), run: async (ids) => { navigate(fillPath(ids)); } });
registerPostRowAction({ id: "ecx-seo-fill", capability: "ecx_seo_edit", title: t("app.fill_missing_seo"), onClick: (row) => navigate(fillPath([row.id])) });

// ------------------------------------------------------------------ chuyên mục / thẻ
function TermSeoBox({ meta, setMeta, term }: TermMetaBoxProps) {
  const seo: PostSeo = meta[META_KEY] ?? {};
  const update = (patch: Partial<PostSeo>) => setMeta(META_KEY, { ...seo, ...patch });
  const ai = useAi();
  const [busy, setBusy] = useState<"title" | "description" | null>(null);
  async function aiFill(field: "title" | "description") {
    setBusy(field);
    try {
      const text = (await ai.run(field === "title" ? "title" : "seo_description", `${term.name}\n\n${term.description ?? ""}`.trim(), SEO_AI)).trim().replace(/^["“]|["”]$/g, "");
      update({ [field]: text });
    } catch (e) { notify.error((e as Error).message); } finally { setBusy(null); }
  }
  return (
    <Stack gap={3}>
      <Field label={t("common.seo_title")} help={<Counter value={seo.title ?? ""} min={30} max={60} />}>
        <TemplateInput value={seo.title ?? ""} placeholder={`${term.name || t("app.category_name")} …`} onChange={(v) => update({ title: v || undefined })} />
        {ai.enabled && term.name && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={busy === "title"} onClick={() => void aiFill("title")}>{t("app.ai_term_title")}</Button>}
      </Field>
      <Field label={t("common.seo_description")} help={<Counter value={seo.description ?? ""} min={120} max={160} />}>
        <TemplateInput multiline value={seo.description ?? ""} placeholder={term.description} onChange={(v) => update({ description: v || undefined })} />
        {ai.enabled && term.name && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={busy === "description"} onClick={() => void aiFill("description")}>{t("app.ai_term_description")}</Button>}
      </Field>
      <Field label={t("app.breadcrumb_title")}><Input value={seo.breadcrumbTitle ?? ""} placeholder={term.name} onChange={(e) => update({ breadcrumbTitle: e.target.value || undefined })} /></Field>
      <Field label={t("app.canonical_url")}><Input value={seo.canonical ?? ""} placeholder="https://" onChange={(e) => update({ canonical: e.target.value || undefined })} /></Field>
      <Field label={t("app.share_image")}><ImageField value={seo.og?.image} onChange={(v) => update({ og: { ...seo.og, image: v } })} /></Field>
      <Field label={t("common.robots")}><RobotsField allowDefault value={seo.robots} onChange={(v) => update({ robots: v })} /></Field>
    </Stack>
  );
}
// Khai qua biến: admin-sdk trước 2.17.1 chưa có khoá capability trong TermMetaBox (lõi vẫn đọc nó)
const termSeoBox = { id: "ecx-seo", capability: "ecx_seo_edit", title: "SEO", component: TermSeoBox };
registerTermMetaBox(termSeoBox);

// ------------------------------------------------------------------ widget bảng tin
function SeoWidget() {
  const content = useContentTypes();
  const types = publicTypesParam(content.postTypes, !!content.query.data || !!content.query.error);
  const { data } = useApi<{ posts: { total: number; good: number; ok: number; bad: number; unscored: number }; notFound: { lastWeek: number }; audit: { score: number } | null }>(types === null ? null : `${API}/dashboard?types=${types}`);
  if (!data) return null;
  const p = data.posts;
  return (
    <Stack gap={2}>
      <FlexRow><span className="ecx-muted" style={{ flex: 1 }}>{t("app.site_audit_score")}</span><ScoreBadge score={data.audit?.score ?? null} size="sm" /></FlexRow>
      <FlexRow><span className="ecx-muted" style={{ flex: 1 }}>{t("app.good_poor_posts")}</span><strong>{p.good} / {p.bad}</strong></FlexRow>
      <FlexRow><span className="ecx-muted" style={{ flex: 1 }}>{t("app.404_errors_7_days")}</span><strong>{data.notFound.lastWeek}</strong></FlexRow>
      <a className="ecx-link" href="/ecx-seo" onClick={(e) => { e.preventDefault(); navigate("/ecx-seo"); }}>{t("app.open_seo")} →</a>
    </Stack>
  );
}
registerDashboardWidget({ id: "ecx-seo", capability: "ecx_seo_edit", title: "SEO", component: SeoWidget });
