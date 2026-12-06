import { useEffect, useMemo, useRef, useState } from "react";
import { AiIcon, Button, Checkbox, Field, Input, Select, Tabs, api, notify, type MetaBoxProps, useAi, useApi } from "@ecomcx/ecomweb-admin-sdk";
import { analyze, quickKeyword, type Check } from "../../frontend/lib/analysis";
import { META_KEY, postTypeSettings, type PostSeo, type SeoSettings } from "../../frontend/lib/settings";
import { extract } from "../../frontend/lib/text";
import { replaceVars, type VarContext } from "../../frontend/lib/vars";
import { SchemaList } from "./schema-editor";
import { API, Counter, Hint, Icon, ImageField, RobotsField, SEO_AI, ScoreBadge, StatusIcon, TemplateInput } from "./ui";
import { t } from "./i18n";

const GROUPS: Array<{ id: Check["group"]; label: string }> = [
  { id: "basic", label: t("seoBox.basic_seo") }, { id: "additional", label: t("seoBox.additional") }, { id: "title", label: t("seoBox.title_description") }, { id: "readability", label: t("seoBox.readability") },
];

function SerpPreview({ title, description, url, date, keyword, siteName }: { title: string; description: string; url: string; date?: string; keyword?: string; siteName?: string }) {
  const [mobile, setMobile] = useState(false);
  let host = "", origin = "", path = "";
  try { const u = new URL(url); host = u.host; origin = u.origin; path = decodeURIComponent(u.pathname).split("/").filter(Boolean).join(" › "); } catch { /* bỏ qua */ }
  // Tô đậm từ khoá trong mô tả như Google
  const parts = keyword ? description.split(new RegExp(`(${keyword.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")})`, "gi")) : [description];
  return (
    <div>
      <div className="ecx-flex" style={{ marginBottom: 6 }}>
        <span className="ecx-muted">{t("seoBox.google_preview")}</span><span className="ecx-spacer" />
        <Button size="sm" variant={mobile ? "ghost" : "secondary"} onClick={() => setMobile(false)} aria-label={t("seoBox.desktop")}>{Icon.desktop(14)}</Button>
        <Button size="sm" variant={mobile ? "secondary" : "ghost"} onClick={() => setMobile(true)} aria-label={t("seoBox.mobile")}>{Icon.mobile(14)}</Button>
      </div>
      <div className={`ecx-serp${mobile ? " mobile" : ""}`}>
        <div className="ecx-serp-site"><span className="ecx-serp-favicon">{(siteName || host).slice(0, 1).toUpperCase()}</span><div><div>{siteName || host}</div><div className="ecx-serp-url">{origin}{path ? ` › ${path}` : ""}</div></div></div>
        <div className="ecx-serp-title">{title.length > 65 ? title.slice(0, 62).trimEnd() + "…" : title || t("seoBox.no_title_yet")}</div>
        <div className="ecx-serp-desc">{date && <span className="ecx-serp-date">{date} — </span>}{parts.map((p, i) => (i % 2 ? <b key={i}>{p}</b> : p))}</div>
      </div>
    </div>
  );
}

function KeywordsInput({ value, onChange }: { value: string[]; onChange(v: string[]): void }) {
  const [text, setText] = useState("");
  const add = (raw: string) => {
    const items = raw.split(",").map((x) => x.trim()).filter(Boolean).filter((x) => !value.some((v) => v.toLowerCase() === x.toLowerCase()));
    if (items.length) onChange([...value, ...items]);
    setText("");
  };
  return (
    <div className="ecx-keywords">
      {value.map((k, i) => (
        <span key={k} className={`ecx-chip${i === 0 ? " primary" : ""}`} title={i === 0 ? t("seoBox.focus_keyword") : t("seoBox.secondary_keywords")}>
          {i === 0 && Icon.star(12)}{k}
          {i > 0 && <button type="button" onClick={() => onChange([k, ...value.filter((x) => x !== k)])} aria-label={t("seoBox.make_focus_keyword")}>{Icon.star(12)}</button>}
          <button type="button" onClick={() => onChange(value.filter((x) => x !== k))} aria-label={t("common.delete")}>{Icon.x(12)}</button>
        </span>
      ))}
      <input value={text} placeholder={value.length ? t("seoBox.add_a_secondary_keyword") : t("seoBox.type_the_focus_keyword_and")}
        onChange={(e) => (e.target.value.endsWith(",") ? add(e.target.value) : setText(e.target.value))}
        onKeyDown={(e) => { if (e.key === "Enter") { e.preventDefault(); add(text); } else if (e.key === "Backspace" && !text && value.length) onChange(value.slice(0, -1)); }}
        onBlur={() => text && add(text)} />
    </div>
  );
}

function SocialPreview({ kind, title, description, image, host }: { kind: "facebook" | "twitter"; title: string; description: string; image?: string; host: string }) {
  return (
    <div className={`ecx-social ${kind}`}>
      <div className="ecx-social-img" style={image ? { backgroundImage: `url("${image}")` } : undefined}>{!image && t("seoBox.no_image_the_featured_image")}</div>
      <div className="ecx-social-body"><div className="ecx-social-host">{host}</div><div className="ecx-social-title">{title}</div><div className="ecx-social-desc">{description}</div></div>
    </div>
  );
}

export function SeoBox(props: MetaBoxProps) {
  const { data: settings } = useApi<SeoSettings>(`${API}/settings`);
  const { data: boot } = useApi<{ site: { title: string; tagline: string; url: string } }>("/admin/bootstrap");
  const seo: PostSeo = props.meta[META_KEY] ?? {};
  const update = (patch: Partial<PostSeo>) => props.setMeta(META_KEY, { ...props.meta[META_KEY], ...patch });
  const [tab, setTab] = useState("general");
  const keywords = seo.focusKeywords ?? [];
  const kw = keywords[0] ?? "";

  // Chuyên mục của bài (để chọn chuyên mục chính)
  const catIds = props.terms?.category ?? [];
  const { data: cats } = useApi<{ items: Array<{ id: number; name: string }> }>(catIds.length > 1 ? "/admin/terms/category?pageSize=500" : null);

  // Từ khoá đã được bài khác dùng chưa (gọi máy chủ, trễ 600ms sau khi gõ)
  const [usedBy, setUsedBy] = useState<{ used: boolean; posts: Array<{ id: number; title: string; type: string }> } | null>(null);
  useEffect(() => {
    if (!kw) { setUsedBy(null); return; }
    const item = setTimeout(() => {
      api.get(`${API}/keyword-check?kw=${encodeURIComponent(kw)}&exclude=${props.post.id ?? 0}`).then(setUsedBy).catch(() => setUsedBy(null));
    }, 600);
    return () => clearTimeout(item);
  }, [kw, props.post.id]);

  const site = boot?.site ?? { title: "", tagline: "", url: props.siteUrl ?? "" };
  const typeCfg = postTypeSettings(settings, props.postType);
  const contentText = useMemo(() => extract(props.content as any).text, [props.content]);
  // AI của core (Cài đặt › AI): nút chỉ hiện khi AI đã bật; plugin khai quyền "ai" trong plugin.json, chủ site tắt / đặt hạn mức riêng được
  const ai = useAi();
  const [aiBusy, setAiBusy] = useState<"title" | "description" | "keywords" | "advice" | null>(null);
  async function aiKeywords() {
    setAiBusy("keywords");
    try {
      const text = await ai.ask("Suggest 3 to 5 SEO focus keywords for this page, in the page language. Return them on one line separated by commas, no numbering, no quotes. Put the single most important keyword first.", `${props.post.title ?? ""}\n\n${contentText}`.slice(0, 6000));
      update({ focusKeywords: [...new Set([...keywords, ...text.split(/[,\n]/).map((x) => x.trim().replace(/^[-*#\d.)\s]+/, "")).filter(Boolean)])].slice(0, 5) });
    } catch (e) { notify.error((e as Error).message); } finally { setAiBusy(null); }
  }
  const [advice, setAdvice] = useState<string | null>(null);
  async function aiAdvice() {
    const bad = result.checks.filter((c) => c.status !== "pass").map((c) => t(c.message, Object.fromEntries((c.args ?? []).map((a, i) => [i, a]))));
    if (!bad.length) { setAdvice(t("seoBox.ai_advice_none")); return; }
    setAiBusy("advice");
    try {
      setAdvice((await ai.ask("You are an SEO editor. For each problem below give one short, concrete fix for THIS page (max 15 words each), in the language of the page. One line per problem, no numbering.", `Focus keyword: ${keywords[0] ?? ""}\nTitle: ${props.post.title ?? ""}\nProblems:\n${bad.join("\n")}\n\nContent:\n${contentText.slice(0, 3000)}`)).trim());
    } catch (e) { notify.error((e as Error).message); } finally { setAiBusy(null); }
  }
  async function aiFill(field: "title" | "description") {
    setAiBusy(field);
    try {
      const text = (await ai.run(field === "title" ? "title" : "seo_description", `${props.post.title ?? ""}\n\n${contentText}`.slice(0, 6000), SEO_AI)).trim().replace(/^["“]|["”]$/g, "");
      update({ [field]: text });
    } catch (e) { notify.error((e as Error).message); } finally { setAiBusy(null); }
  }
  const vars: VarContext = {
    site: { title: site.title, tagline: site.tagline, url: site.url }, sep: settings?.general?.separator || "-",
    post: { id: props.post.id, type: props.postType, title: props.post.title, excerpt: props.excerpt, contentText, link: props.link, publishedAt: props.post.publishedAt ?? new Date().toISOString(), updatedAt: props.post.updatedAt },
    locale: props.locale,
  };
  const titleTpl = seo.title || typeCfg.title || "%title% %sep% %sitename%";
  const descTpl = seo.description || typeCfg.description || "%excerpt%";
  const title = replaceVars(titleTpl, vars);
  const description = replaceVars(descTpl, vars);
  // Bản xem trước theo slug đang sửa (chưa lưu): thay đoạn cuối của đường dẫn bằng slug hiện tại
  const slugNow = props.post.slug ?? "";
  const link0 = props.link ?? "";
  const link = slugNow && link0 && link0 !== "/" ? link0.replace(/[^/]*(\/?)$/, `${slugNow}$1`) : link0;
  const url = (props.siteUrl ?? site.url) + link;

  const countLinks = !!settings && settings.modules?.linkCounter !== false;
  const result = useMemo(() => analyze({
    keyword: kw, title, description, slug: props.post.slug ?? "", content: props.content as any, siteUrl: props.siteUrl ?? site.url,
    usedByOther: usedBy ? usedBy.used : null, countLinks,
  }), [kw, title, description, props.post.slug, props.content, props.siteUrl, site.url, usedBy, countLinks]);

  // Lưu điểm cùng bài (không đánh dấu "Chưa lưu") để danh sách bài và bảng điều khiển hiển thị
  const last = useRef<string>("");
  useEffect(() => {
    if (!settings || (props.post.id && props.content === undefined)) return;
    const { score, links } = result;
    const sig = countLinks ? `${score}|${links.internal}|${links.external}` : String(score);
    if (sig === last.current) return;
    last.current = sig;
    const changedLinks = countLinks && (seo.links?.internal !== links.internal || seo.links?.external !== links.external);
    if (seo.score !== score || changedLinks)
      props.setMeta(META_KEY, { ...props.meta[META_KEY], score, ...(countLinks ? { links } : {}) }, { silent: true });
  }, [settings, countLinks, result, props.content]);

  const [open, setOpen] = useState<Record<string, boolean>>({ basic: true });
  const host = (() => { try { return new URL(url).host; } catch { return ""; } })();
  const featured = props.featuredMedia?.url;

  if (settings && typeCfg.hideMetaBox) return <p className="ecx-muted" style={{ margin: 0 }}>{t("seoBox.the_seo_box_is_hidden")}</p>;

  return (
    <div className="ecx-box">
      <div className="ecx-box-head">
        <ScoreBadge score={result.score} size="lg" />
        <div><strong>{kw ? t("seoBox.seo_score") : t("seoBox.no_focus_keyword_yet")}</strong><div className="ecx-muted">{countLinks
          ? t("seoBox.words_internal_links_external_links", { wordCount: result.wordCount, internal: result.links.internal, external: result.links.external })
          : t("seoBox.word_count", { wordCount: result.wordCount })}</div></div>
      </div>
      <Tabs value={tab} onChange={setTab} items={[{ value: "general", label: t("common.general") }, { value: "advanced", label: t("seoBox.advanced") }, { value: "social", label: t("seoBox.social") }, { value: "schema", label: t("seoBox.schema") }]} />
      <div style={{ paddingTop: 14 }}>
        {tab === "general" && (
          <div className="ecx-grid" style={{ gap: 14 }}>
            <SerpPreview siteName={site.title} title={title} description={description} url={url} keyword={kw} />
            {props.setSlug && (
              <Field label={t("seoBox.slug")} help={t("seoBox.slug_help")}>
                <Input value={props.post.slug ?? ""} placeholder={t("seoBox.slug_placeholder")} onChange={(e) => props.setSlug!(e.target.value)} />
              </Field>
            )}
            <Field label={t("common.seo_title")} help={<Counter value={title} min={30} max={60} />}>
              <TemplateInput value={seo.title ?? ""} placeholder={typeCfg.title} onChange={(v) => update({ title: v || undefined })} />
              {ai.enabled && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={aiBusy === "title"} onClick={() => void aiFill("title")}>{t("seoBox.ai_generate")}</Button>}
            </Field>
            <Field label={t("common.seo_description")} help={<Counter value={description} min={120} max={160} />}>
              <TemplateInput multiline value={seo.description ?? ""} placeholder={typeCfg.description} onChange={(v) => update({ description: v || undefined })} />
              {ai.enabled && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={aiBusy === "description"} onClick={() => void aiFill("description")}>{t("seoBox.ai_generate")}</Button>}
            </Field>
            <Field label={t("seoBox.focus_keyword")} help={t("seoBox.the_first_keyword_is_the")}>
              <KeywordsInput value={keywords} onChange={(v) => update({ focusKeywords: v })} />
              {ai.enabled && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={aiBusy === "keywords"} onClick={() => void aiKeywords()}>{t("seoBox.ai_keywords")}</Button>}
            </Field>
            {keywords.length > 1 && (
              <div className="ecx-grid" style={{ gap: 4 }}>
                {keywords.slice(1).map((k) => {
                  const q = quickKeyword(k, title, description, props.content as any);
                  return <div key={k} className="ecx-flex ecx-muted"><strong style={{ color: "var(--app-fg)" }}>{k}</strong>
                    <StatusIcon status={q.title ? "pass" : "warning"} />{t("seoBox.title")}<StatusIcon status={q.description ? "pass" : "warning"} />{t("seoBox.description")}<StatusIcon status={q.content ? "pass" : "warning"} />{t("seoBox.content")}</div>;
                })}
              </div>
            )}
            {usedBy?.used && <Hint tone="warn">{t("seoBox.this_keyword_is_already_the", { posts: usedBy.posts.map((p) => p.title).join(", ") })}</Hint>}
            {catIds.length > 1 && (
              <Field label={t("seoBox.primary_category")} help={t("seoBox.used_for_breadcrumbs_category_and")}>
                <Select value={String(seo.primaryTerm?.category ?? catIds[0])} onChange={(e) => update({ primaryTerm: { ...seo.primaryTerm, category: Number(e.target.value) } })}
                  options={catIds.map((id) => ({ value: String(id), label: cats?.items.find((c) => c.id === id)?.name ?? `#${id}` }))} />
              </Field>
            )}
            <Checkbox checked={!!seo.pillar} onChange={(v) => update({ pillar: v || undefined })} label={t("seoBox.pillar_content")} description={t("seoBox.the_most_important_post_on")} />
            {ai.enabled && <div>
              <Button icon={<AiIcon />} size="sm" variant="secondary" loading={aiBusy === "advice"} onClick={() => void aiAdvice()}>{t("seoBox.ai_advice")}</Button>
              {advice && <p className="ecx-muted" style={{ whiteSpace: "pre-line", marginTop: 8 }}>{advice}</p>}
            </div>}
            <div>
              {GROUPS.map((g) => {
                const list = result.checks.filter((c) => c.group === g.id);
                if (!list.length) return null;
                const bad = list.filter((c) => c.status === "fail").length, warn = list.filter((c) => c.status === "warning").length;
                return (
                  <div key={g.id} className="ecx-group">
                    <button type="button" onClick={() => setOpen({ ...open, [g.id]: !open[g.id] })}>
                      {g.label}<span className="ecx-spacer" />
                      {bad > 0 ? <span className="ecx-pill fail">{t("seoBox.errors", { bad })}</span> : warn > 0 ? <span className="ecx-pill warning">{t("seoBox.to_improve", { warn })}</span> : <span className="ecx-pill pass">{t("seoBox.good")}</span>}
                      <span style={{ transform: open[g.id] ? "rotate(180deg)" : undefined, display: "inline-flex" }}>{Icon.chevron(14)}</span>
                    </button>
                    {open[g.id] && <div className="ecx-checks">{list.map((c) => <div key={c.id} className="ecx-check"><StatusIcon status={c.status} /><span>{t(c.message, Object.fromEntries((c.args ?? []).map((a, i) => [i, a])))}</span></div>)}</div>}
                  </div>
                );
              })}
            </div>
          </div>
        )}

        {tab === "advanced" && (
          <div className="ecx-grid" style={{ gap: 14 }}>
            <Field label={t("common.robots")}><RobotsField value={seo.robots} onChange={(v) => update({ robots: v })} allowDefault defaultLabel={t("seoBox.use_the_content_type_settings")} /></Field>
            <Field label={t("seoBox.advanced_snippet")} help={t("seoBox.1_no_limit")}>
              <div className="ecx-flex">
                <span className="ecx-muted">{t("seoBox.snippet_length")}</span><Input type="number" style={{ width: 90 }} value={seo.advancedRobots?.maxSnippet ?? ""} placeholder="-1" onChange={(e) => update({ advancedRobots: { ...seo.advancedRobots, maxSnippet: e.target.value === "" ? undefined : Number(e.target.value) } })} />
                <span className="ecx-muted">{t("seoBox.image_preview")}</span>
                <Select value={seo.advancedRobots?.maxImagePreview ?? ""} onChange={(e) => update({ advancedRobots: { ...seo.advancedRobots, maxImagePreview: (e.target.value || undefined) as any } })}
                  options={[{ value: "", label: t("seoBox.default") }, { value: "large", label: t("seoBox.large") }, { value: "standard", label: t("seoBox.standard") }, { value: "none", label: t("seoBox.none") }]} />
                <span className="ecx-muted">{t("seoBox.video_seconds")}</span><Input type="number" style={{ width: 90 }} value={seo.advancedRobots?.maxVideoPreview ?? ""} placeholder="-1" onChange={(e) => update({ advancedRobots: { ...seo.advancedRobots, maxVideoPreview: e.target.value === "" ? undefined : Number(e.target.value) } })} />
              </div>
            </Field>
            <Field label={t("seoBox.canonical_url")} help={t("seoBox.leave_empty_this_page_enter")}>
              <Input value={seo.canonical ?? ""} placeholder={url} onChange={(e) => update({ canonical: e.target.value || undefined })} />
            </Field>
            <Field label={t("seoBox.name_in_breadcrumbs")} help={t("seoBox.leave_empty_post_title")}>
              <Input value={seo.breadcrumbTitle ?? ""} placeholder={props.post.title} onChange={(e) => update({ breadcrumbTitle: e.target.value || undefined })} />
            </Field>
          </div>
        )}

        {tab === "social" && (
          <div className="ecx-grid-2">
            <div className="ecx-grid" style={{ gap: 12 }}>
              <strong>Facebook / Zalo</strong>
              <SocialPreview kind="facebook" host={host} title={seo.og?.title || title} description={seo.og?.description || description} image={seo.og?.image?.url || featured || settings?.social?.ogImage?.url} />
              <Field label={t("seoBox.title_2")}><Input value={seo.og?.title ?? ""} placeholder={title} onChange={(e) => update({ og: { ...seo.og, title: e.target.value || undefined } })} /></Field>
              <Field label={t("common.description")}><Input value={seo.og?.description ?? ""} placeholder={description} onChange={(e) => update({ og: { ...seo.og, description: e.target.value || undefined } })} /></Field>
              <Field label={t("seoBox.image")} help={t("seoBox.recommended_1200_630_leave_empty")}><ImageField value={seo.og?.image} onChange={(v) => update({ og: { ...seo.og, image: v } })} /></Field>
            </div>
            <div className="ecx-grid" style={{ gap: 12 }}>
              <strong>X (Twitter)</strong>
              <Checkbox checked={seo.twitter?.useOg !== false} onChange={(v) => update({ twitter: { ...seo.twitter, useOg: v } })} label={t("seoBox.same_as_facebook")} />
              {seo.twitter?.useOg === false && <>
                <SocialPreview kind="twitter" host={host} title={seo.twitter?.title || title} description={seo.twitter?.description || description} image={seo.twitter?.image?.url || featured} />
                <Field label={t("seoBox.card_type")}><Select value={seo.twitter?.card ?? ""} onChange={(e) => update({ twitter: { ...seo.twitter, card: (e.target.value || undefined) as any } })}
                  options={[{ value: "", label: t("seoBox.default") }, { value: "summary_large_image", label: t("seoBox.large_image") }, { value: "summary", label: t("seoBox.summary_small_image") }]} /></Field>
                <Field label={t("seoBox.title_2")}><Input value={seo.twitter?.title ?? ""} onChange={(e) => update({ twitter: { ...seo.twitter, title: e.target.value || undefined } })} /></Field>
                <Field label={t("common.description")}><Input value={seo.twitter?.description ?? ""} onChange={(e) => update({ twitter: { ...seo.twitter, description: e.target.value || undefined } })} /></Field>
                <Field label={t("seoBox.image")}><ImageField value={seo.twitter?.image} onChange={(v) => update({ twitter: { ...seo.twitter, image: v } })} /></Field>
              </>}
            </div>
          </div>
        )}

        {tab === "schema" && (
          <div className="ecx-grid" style={{ gap: 14 }}>
            {typeCfg.schemaType && typeCfg.schemaType !== "none" && ["Article", "BlogPosting", "NewsArticle"].includes(typeCfg.schemaType) && (
              <Checkbox checked={!seo.disableDefaultSchema} onChange={(v) => update({ disableDefaultSchema: !v || undefined })}
                label={t("seoBox.default_schema", { schemaType: typeCfg.schemaType })} description={t("seoBox.from_the_content_type_settings")} />
            )}
            <SchemaList value={(seo.schemas ?? []) as any} onChange={(v) => update({ schemas: v })} />
            <Hint>{t("seoBox.check_the_result_with_google")} <a className="ecx-link" href={`https://search.google.com/test/rich-results?url=${encodeURIComponent(url)}`} target="_blank" rel="noreferrer">{t("seoBox.open_the_tool")} {Icon.external(12)}</a></Hint>
          </div>
        )}
      </div>
    </div>
  );
}
