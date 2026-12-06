// Core 1.45.0 slots: SEO fields in the content list's quick edit, a "no keyword" shortcut in its filter bar,
// and SEO commands in the command palette. Older cores never render these slots or run the filter.
import { useState } from "react";
import { Checkbox, Field, Input, Textarea, addFilter, can, navigate, registerSlot, useApi } from "@ecomcx/ecomweb-admin-sdk";
import { META_KEY, type PostSeo } from "../../frontend/lib/settings";
import { t } from "./i18n";
import { API } from "./ui";

/** Quick edit: SEO title, description and noindex, saved with the rest of the quick edit through core's setMeta. */
export function QuickEditSeo(props: { post?: { meta?: Record<string, unknown> }; setMeta(key: string, value: unknown): void }) {
  return can("ecx_seo_edit") ? <QuickEditFields {...props} /> : null;
}

function QuickEditFields({ post, setMeta }: { post?: { meta?: Record<string, unknown> }; setMeta(key: string, value: unknown): void }) {
  const base = (post?.meta?.[META_KEY] ?? {}) as PostSeo;
  const [value, setValue] = useState({ title: base.title ?? "", description: base.description ?? "", noindex: !!base.robots?.noindex });
  const update = (patch: Partial<typeof value>) => {
    const next = { ...value, ...patch };
    setValue(next);
    const robots = { ...(base.robots ?? {}), noindex: next.noindex || undefined };
    setMeta(META_KEY, {
      ...base, title: next.title.trim() || undefined, description: next.description.trim() || undefined,
      robots: Object.values(robots).some((v) => v !== undefined) ? robots : undefined,
    });
  };
  return (
    <fieldset className="ecx-quick-seo" style={{ border: 0, padding: 0, margin: "12px 0 0", display: "grid", gap: 10 }}>
      <legend style={{ fontWeight: 600, marginBottom: 6 }}>SEO</legend>
      <Field label={t("quick.seo_title")}><Input aria-label={t("quick.seo_title")} value={value.title} maxLength={200} onChange={(e) => update({ title: e.target.value })} /></Field>
      <Field label={t("quick.seo_description")}><Textarea aria-label={t("quick.seo_description")} rows={2} value={value.description} maxLength={500} onChange={(e) => update({ description: e.target.value })} /></Field>
      <Checkbox checked={value.noindex} onChange={(v) => update({ noindex: v })} label={t("quick.noindex")} />
    </fieldset>
  );
}

/** Filter bar shortcut: published items of this type without a focus keyword, opened in SEO bulk edit. */
export function NoKeywordFilter(props: { context?: { type?: string } }) {
  return can("ecx_seo_edit") ? <NoKeywordLink {...props} /> : null;
}

function NoKeywordLink({ context }: { context?: { type?: string } }) {
  const type = context?.type ?? "post";
  const { data } = useApi<{ result: { total: number } }>(`${API}/bulk?type=${encodeURIComponent(type)}&status=publish&filter=noKeyword&page=1`);
  const total = data?.result?.total ?? 0;
  if (!total) return null;
  const to = `/ecx-seo/bulk?type=${encodeURIComponent(type)}&filter=noKeyword`;
  return (
    <a className="ecx-link ecx-list-shortcut" href={to} onClick={(e) => { e.preventDefault(); navigate(to); }}>
      {t("quick.no_keyword_count", { count: total })}
    </a>
  );
}

type Command = { id: string; label: string; description?: string; group?: string; keywords?: string[]; onSelect(): void };

const fold = (s: string) => s.normalize("NFD").replace(/[̀-ͯ]/g, "").replace(/đ/g, "d").toLowerCase();

export function seoCommands(query: string, allowed: (cap: string) => boolean): Command[] {
  const group = "SEO";
  const all: Array<Command & { cap: string }> = [
    { id: "ecx-seo:audit", cap: "ecx_seo_analysis", label: t("commands.audit"), keywords: ["seo", "audit", "kiem tra"], onSelect: () => navigate("/ecx-seo/analysis") },
    { id: "ecx-seo:no-description", cap: "ecx_seo_edit", label: t("commands.no_description"), keywords: ["seo", "meta", "description", "mo ta"], onSelect: () => navigate("/ecx-seo/bulk?filter=noDescription") },
    { id: "ecx-seo:no-keyword", cap: "ecx_seo_edit", label: t("commands.no_keyword"), keywords: ["seo", "keyword", "tu khoa"], onSelect: () => navigate("/ecx-seo/bulk?filter=noKeyword") },
    { id: "ecx-seo:redirect", cap: "ecx_seo_redirects", label: t("commands.add_redirect"), keywords: ["seo", "redirect", "301", "chuyen huong"], onSelect: () => navigate("/ecx-seo/redirects?new=1") },
    { id: "ecx-seo:404", cap: "ecx_seo_404", label: t("commands.broken_links"), keywords: ["seo", "404", "broken", "link hong"], onSelect: () => navigate("/ecx-seo/404") },
    { id: "ecx-seo:sitemap", cap: "ecx_seo_settings", label: t("commands.sitemap"), keywords: ["seo", "sitemap", "xml"], onSelect: () => navigate("/ecx-seo/sitemap") },
  ];
  const q = fold(query.trim());
  return all
    .filter((c) => allowed(c.cap))
    .filter((c) => !q || [c.label, ...(c.keywords ?? [])].some((text) => fold(text).includes(q)))
    .map(({ cap: _cap, ...c }) => ({ ...c, group }));
}

export function registerCoreSlots() {
  const host = (globalThis as any).__CMS_ADMIN__;
  if (typeof host?.registerSlot !== "function") return; // core without generic slots (and unit tests)
  registerSlot({ slot: "content.quick_edit.fields", id: "ecx-seo/quick", component: QuickEditSeo, priority: 20 });
  registerSlot({ slot: "content.list.filters", id: "ecx-seo/no-keyword", component: NoKeywordFilter, priority: 20 });
  if (typeof host.hooks?.addFilter === "function") addFilter<Command[]>("admin.command_palette.commands", "ecx-seo", (commands, query: string = "") =>
    // Only when the person typed something: an empty palette keeps core's own list
    query.trim() ? [...commands, ...seoCommands(query, can)] : commands);
}
