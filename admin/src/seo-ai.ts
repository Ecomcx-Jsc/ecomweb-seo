import { api, type MetaBoxProps } from "@ecomcx/ecomweb-admin-sdk";
import { analyze, type AnalysisResult } from "../../frontend/lib/analysis";
import { META_KEY, postTypeSettings, type PostSeo, type SeoSettings } from "../../frontend/lib/settings";
import { extract } from "../../frontend/lib/text";
import { replaceVars, type VarContext } from "../../frontend/lib/vars";
import { t } from "./i18n";

export interface SiteInfo { title: string; tagline: string; url: string }

/** Title, description and score of the open article exactly as the SEO box shows them. */
export function seoState(props: MetaBoxProps, settings: SeoSettings | undefined, site: SiteInfo, contentText: string, usedByOther: boolean | null = null) {
  const seo: PostSeo = props.meta[META_KEY] ?? {};
  const typeCfg = postTypeSettings(settings, props.postType);
  const vars: VarContext = {
    site: { title: site.title, tagline: site.tagline, url: site.url }, sep: settings?.general?.separator || "-",
    post: { id: props.post.id, type: props.postType, title: props.post.title, excerpt: props.excerpt, contentText, link: props.link, publishedAt: props.post.publishedAt ?? new Date().toISOString(), updatedAt: props.post.updatedAt },
    locale: props.locale,
  };
  const titleTpl = seo.title || typeCfg.title || "%title% %sep% %sitename%";
  const descTpl = seo.description || typeCfg.description || "%excerpt%";
  const title = replaceVars(titleTpl, vars), description = replaceVars(descTpl, vars);
  const countLinks = !!settings && settings.modules?.linkCounter !== false;
  const analysis = (): AnalysisResult => analyze({
    keyword: seo.focusKeywords?.[0] ?? "", title, description, slug: props.post.slug ?? "", content: props.content as any,
    siteUrl: props.siteUrl ?? site.url, usedByOther, countLinks,
  });
  return { seo, typeCfg, vars, titleTpl, descTpl, title, description, countLinks, analysis };
}

let loaded: Promise<[SeoSettings | undefined, SiteInfo]> | null = null;
const load = (url: string) => (loaded ??= Promise.all([
  api.get("/plugins/ecomcx-seo/settings") as Promise<SeoSettings>,
  api.get("/admin/bootstrap").then((b: { site: SiteInfo }) => b.site) as Promise<SiteInfo>,
]).catch((): [undefined, SiteInfo] => { loaded = null; return [undefined, { title: "", tagline: "", url }]; }));

/** What the chat beside the article may read and set in the SEO box, and what the score still complains about (CMS with article fields; older ones ignore it). */
export async function seoArticleAi(props: MetaBoxProps) {
  const [settings, site] = await load(props.siteUrl ?? "");
  const state = seoState(props, settings, site, extract(props.content as any).text);
  if (settings && state.typeCfg.hideMetaBox) return null;
  const { seo } = state;
  const result = state.analysis();
  const key = (name: string) => `${META_KEY}.${name}`;
  return {
    fields: [
      { key: key("focusKeywords"), label: t("seoBox.focus_keyword"), type: "list" as const, value: seo.focusKeywords ?? [], hint: "The first one is the main keyword: 2 to 5 words people really search for, taken from the topic of the article. Set it before the other SEO fields" },
      { key: key("title"), label: t("common.seo_title"), value: seo.title ?? "", bestMin: 30, bestMax: 60, hint: `Shown on Google, with the main keyword in the first half. Now shows: ${state.title}` },
      { key: key("description"), label: t("common.seo_description"), value: seo.description ?? "", bestMin: 120, bestMax: 160, hint: `Shown on Google, containing the main keyword. Now shows: ${state.description.slice(0, 160)}` },
      { key: key("breadcrumbTitle"), label: t("seoBox.name_in_breadcrumbs"), value: seo.breadcrumbTitle ?? "" },
      { key: key("canonical"), label: t("seoBox.canonical_url"), value: seo.canonical ?? "", hint: "Only when the owner gives the address" },
      { key: key("pillar"), label: t("seoBox.pillar_content"), type: "boolean" as const, value: !!seo.pillar },
      { key: key("og.title"), label: "Facebook – title", value: seo.og?.title ?? "" },
      { key: key("og.description"), label: "Facebook – description", value: seo.og?.description ?? "" },
      { key: key("twitter.title"), label: "X – title", value: seo.twitter?.title ?? "", hint: "Only shown when X does not reuse the Facebook text" },
      { key: key("twitter.description"), label: "X – description", value: seo.twitter?.description ?? "" },
      { key: key("score"), label: t("seoBox.seo_score"), type: "number" as const, value: result.score, readOnly: true, hint: "0 to 100, counted by the box itself" },
    ],
    checks: result.checks.filter((c) => c.status !== "pass").sort((a, b) => b.weight - a.weight)
      .map((c) => t(c.message, Object.fromEntries((c.args ?? []).map((a, i) => [i, a])))),
  };
}
