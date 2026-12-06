// File ở gốc website do plugin phục vụ (khai báo trong plugin.json → frontend.routes).
import { applyFilters, cmsFetch, getPosts, pluginFetch, type Post, type Site } from "@ecomcx/ecomweb-theme-sdk";
import { seoSettings } from "./lib/page";
import { inSitemap, on, postNoindex, type SeoSettings } from "./lib/settings";
import { chunks, latest, sitemapPerPage, type Entry } from "./lib/sitemap-split";
import { extract, stripTags, youtubeEmbed, youtubeThumb } from "./lib/text";
import { words } from "./lib/words";

const xmlEscape = (s: string) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&apos;");
const xml = (body: string) => new Response(`<?xml version="1.0" encoding="UTF-8"?>\n${body}`, { headers: { "content-type": "application/xml; charset=utf-8", "cache-control": "public, max-age=600" } });
const text = (body: string) => new Response(body, { headers: { "content-type": "text/plain; charset=utf-8", "cache-control": "public, max-age=600" } });
const notFound = () => new Response("Not found", { status: 404 });
const abs = (base: string, u: string) => (/^https?:\/\//.test(u) ? u : base + (u.startsWith("/") ? u : "/" + u));
/** The content API failed: tell crawlers to come back instead of serving an empty (or partial) list they would trust. */
const unavailable = () => new Response("Temporarily unavailable, try again later.", {
  status: 503, headers: { "content-type": "text/plain; charset=utf-8", "cache-control": "no-store", "retry-after": "300" },
});

const PER_PAGE = 100;

/**
 * Newest posts of each type, page by page, until `stop` says the rest is too old or `max` posts per type are read.
 * A failed request throws so the route answers 503 rather than a short sitemap.
 */
async function newest(site: Site, types: string[], opts: { max: number; withContent?: boolean; stop?: (p: Post) => boolean }) {
  const lists = await Promise.all(types.map(async (type) => {
    const out: Post[] = [];
    for (let page = 1; out.length < opts.max; page++) {
      const r = await getPosts({ type, perPage: PER_PAGE, page, orderBy: "date", order: "desc", withContent: opts.withContent, locale: site.locale });
      for (const p of r.items) {
        if (opts.stop?.(p)) return out;
        out.push(p);
      }
      if (!r.items.length || page >= (r.totalPages ?? 1)) break;
    }
    return out.slice(0, opts.max);
  }));
  return lists.flat();
}

/** Sitemap Google News: bài 2 ngày gần nhất (tối đa 1000). */
export async function newsSitemap(_req: Request, { site }: { site: Site }) {
  const s = seoSettings(site);
  if (!s?.modules?.newsSitemap) return notFound();
  const base = site.url.replace(/\/$/, "");
  const since = Date.now() - 2 * 86_400_000;
  const exclude = new Set((s.sitemap.news.excludeTerms ?? []).map(Number));
  const types = s.sitemap.news.postTypes?.length ? s.sitemap.news.postTypes : ["post"];
  let found: Post[];
  try { found = await newest(site, types, { max: 1000, stop: (p) => !!p.publishedAt && Date.parse(p.publishedAt) < since }); }
  catch { return unavailable(); }
  const posts = found
    .filter((p) => p.publishedAt && Date.parse(p.publishedAt) >= since && inSitemap(s, p) && !((p.terms?.category ?? []) as any[]).some((c) => exclude.has(c.id)))
    .sort((a, b) => Date.parse(b.publishedAt!) - Date.parse(a.publishedAt!))
    .slice(0, 1000);
  const name = s.sitemap.news.publicationName || site.title;
  return xml(`<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:news="http://www.google.com/schemas/sitemap-news/0.9">
${posts.map((p) => `  <url>
    <loc>${xmlEscape(abs(base, p.link))}</loc>
    <news:news>
      <news:publication><news:name>${xmlEscape(name)}</news:name><news:language>${xmlEscape(p.locale || site.locale)}</news:language></news:publication>
      <news:publication_date>${new Date(p.publishedAt!).toISOString()}</news:publication_date>
      <news:title>${xmlEscape(p.title)}</news:title>
    </news:news>
  </url>`).join("\n")}
</urlset>`);
}

/** Sitemap video: video trong nội dung bài (file tải lên, YouTube, Vimeo). */
export async function videoSitemap(_req: Request, { site }: { site: Site }) {
  const s = seoSettings(site);
  if (!s?.modules?.videoSitemap) return notFound();
  const base = site.url.replace(/\/$/, "");
  let posts: Post[];
  try { posts = (await newest(site, s.sitemap.video.postTypes?.length ? s.sitemap.video.postTypes : ["post", "page"], { max: 2000, withContent: true })).filter((p) => inSitemap(s, p)); }
  catch { return unavailable(); }
  const entries: string[] = [];
  for (const p of posts) {
    const videos = extract(p.content as any).videos;
    if (!videos.length) continue;
    const desc = stripTags(p.excerpt || "") || p.title;
    const thumbFallback = p.featuredMedia?.url ? abs(base, p.featuredMedia.url) : undefined;
    const tags = videos.map((v) => {
      const thumb = v.kind === "youtube" ? youtubeThumb(v.src) : v.poster ? abs(base, v.poster) : thumbFallback;
      if (!thumb) return "";
      return `    <video:video>
      <video:thumbnail_loc>${xmlEscape(thumb)}</video:thumbnail_loc>
      <video:title>${xmlEscape(v.title || p.title)}</video:title>
      <video:description>${xmlEscape(desc.slice(0, 2000))}</video:description>
      ${v.kind === "file" ? `<video:content_loc>${xmlEscape(abs(base, v.src))}</video:content_loc>` : `<video:player_loc>${xmlEscape(v.kind === "youtube" ? youtubeEmbed(v.src) : v.src)}</video:player_loc>`}
      ${p.publishedAt ? `<video:publication_date>${new Date(p.publishedAt).toISOString()}</video:publication_date>` : ""}
    </video:video>`;
    }).filter(Boolean);
    if (tags.length) entries.push(`  <url>\n    <loc>${xmlEscape(abs(base, p.link))}</loc>\n${tags.join("\n")}\n  </url>`);
  }
  return xml(`<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:video="http://www.google.com/schemas/sitemap-video/1.1">\n${entries.join("\n")}\n</urlset>`);
}

/** llms.txt — tóm tắt website cho trợ lý AI (định dạng Markdown theo llmstxt.org). */
export async function llmsTxt(_req: Request, { site }: { site: Site }) {
  const s = seoSettings(site);
  if (!s?.modules?.llmsTxt) return notFound();
  const base = site.url.replace(/\/$/, "");
  const cfg = s.llmsTxt ?? { postTypes: ["post", "page"], limit: 50, extra: "" };
  const lines = [`# ${site.title}`, "", site.tagline ? `> ${site.tagline}` : "", ""];
  const w = words(site);
  const label: Record<string, string> = { post: w.posts, page: w.pages };
  for (const type of cfg.postTypes?.length ? cfg.postTypes : ["post", "page"]) {
    let items: Post[];
    try { items = (await newest(site, [type], { max: Math.min(200, cfg.limit || 50) })).filter((p) => !postNoindex(s, p)); }
    catch { return unavailable(); }
    if (!items.length) continue;
    lines.push(`## ${label[type] ?? type}`, "");
    for (const p of items) lines.push(`- [${p.title}](${abs(base, p.link)})${p.excerpt ? `: ${stripTags(p.excerpt).slice(0, 200)}` : ""}`);
    lines.push("");
  }
  if (cfg.extra?.trim()) lines.push(cfg.extra.trim(), "");
  return text(lines.filter((l, i, a) => !(l === "" && a[i - 1] === "")).join("\n"));
}

/** Khoá xác minh IndexNow (lấy từ máy chủ). */
export async function indexNowKey(_req: Request, { site }: { site: Site }) {
  if (!seoSettings(site)?.modules?.indexNow) return notFound();
  try { return text((await pluginFetch<{ key: string }>("ecomcx-seo", "/indexnow/key", { noStore: true })).key); }
  catch { return notFound(); }
}

// ------------------------------------------------------------------ sitemap_index.xml (bảng dễ đọc như Rank Math)

type Row = { loc: string; lastmod?: string | null; type: string; alternates?: Record<string, string>; images?: string[]; priority?: number | null; changeFrequency?: string | null };

/** Every sitemap entry (core's list, then the "sitemap.entries" filter), each tagged with its content type or taxonomy. */
async function sitemapEntries(site: Site, s: SeoSettings | undefined, base: string): Promise<Entry[]> {
  const rows = await cmsFetch<Row[]>("/sitemap", { tags: ["posts"] });
  const typeOf = new Map(rows.map((u) => [base + u.loc, u.type]));
  const list = await applyFilters("sitemap.entries", [
    { url: base + "/", changeFrequency: "daily", priority: 1 } as any,
    ...rows.map((u) => ({
      url: base + u.loc, lastModified: u.lastmod ?? undefined,
      priority: u.priority ?? (u.type === "page" ? 0.8 : u.type === "post" ? 0.7 : 0.5), changeFrequency: u.changeFrequency ?? undefined,
      images: u.images?.map((i) => abs(base, i)),
      alternates: Object.keys(u.alternates ?? {}).length > 1 ? { languages: Object.fromEntries(Object.entries(u.alternates!).map(([l, p]) => [l, base + p])) } : undefined,
    })),
  ], { site }, site);
  // The home page sits with the pages; entries other plugins add go to "other"
  return list.map((e: any) => ({ ...e, group: e.url === base + "/" ? "page" : typeOf.get(e.url) ?? "other" }));
}

const STYLE_PI = '<?xml-stylesheet type="text/xsl" href="/sitemap.xsl"?>\n';
const sitemapXml = (body: string, maxAge = 300) => new Response(`<?xml version="1.0" encoding="UTF-8"?>\n${STYLE_PI}${body}`, { headers: { "content-type": "application/xml; charset=utf-8", "cache-control": `public, max-age=${maxAge}` } });

/**
 * /sitemap_index.xml: an index of sitemaps, one per content type or taxonomy, split every `sitemap.perPage` URLs (default 200).
 * /sitemap_index.xml?type=post&page=2: one of those sitemaps. A failed content API answers 503 (never an empty or partial list).
 * Plugin routes are exact paths, so the sitemaps are addressed by query string rather than post-sitemap2.xml.
 */
export async function sitemapMain(req: Request, { site }: { site: Site }) {
  const s = seoSettings(site);
  if (!on(s, "sitemap")) return notFound();
  const base = site.url.replace(/\/$/, "");
  let entries: Entry[];
  try { entries = await sitemapEntries(site, s, base); }
  catch { return unavailable(); }
  const parts = chunks(entries, sitemapPerPage(s));
  const query = new URL(req.url).searchParams;
  const type = query.get("type");

  if (type === null) {
    const items = parts.map((c) => {
      const lm = latest(c.entries);
      return `<sitemap><loc>${xmlEscape(`${base}/sitemap_index.xml?type=${encodeURIComponent(c.group)}&page=${c.page}`)}</loc>${lm ? `<lastmod>${new Date(lm).toISOString()}</lastmod>` : ""}</sitemap>`;
    }).join("");
    return sitemapXml(`<sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">${items}</sitemapindex>`);
  }

  const page = Number(query.get("page") ?? "1");
  const part = parts.find((c) => c.group === type && c.page === page);
  if (!part) return notFound();
  const body = part.entries.map((e: any) => {
    const lm = e.lastModified ? new Date(e.lastModified).toISOString() : "";
    const alts = Object.entries(e.alternates?.languages ?? {}).map(([l, h]) => `<xhtml:link rel="alternate" hreflang="${xmlEscape(l)}" href="${xmlEscape(String(h))}"/>`).join("");
    const imgs = (e.images ?? []).map((i: string) => `<image:image><image:loc>${xmlEscape(i)}</image:loc></image:image>`).join("");
    return `<url><loc>${xmlEscape(e.url)}</loc>${lm ? `<lastmod>${lm}</lastmod>` : ""}${e.changeFrequency ? `<changefreq>${e.changeFrequency}</changefreq>` : ""}${e.priority != null ? `<priority>${e.priority}</priority>` : ""}${alts}${imgs}</url>`;
  }).join("");
  return sitemapXml(`<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:image="http://www.google.com/schemas/sitemap-image/1.1" xmlns:xhtml="http://www.w3.org/1999/xhtml">${body}</urlset>`);
}

/** Stylesheet hiển thị sitemap thành bảng (URL, ảnh, ngôn ngữ, ưu tiên, cập nhật); chỉ ảnh hưởng khi mở bằng trình duyệt. */
export async function sitemapXsl() {
  return new Response(XSL, { headers: { "content-type": "text/xsl; charset=utf-8", "cache-control": "public, max-age=3600" } });
}

const XSL = `<?xml version="1.0" encoding="UTF-8"?>
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:s="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:image="http://www.google.com/schemas/sitemap-image/1.1" xmlns:xhtml="http://www.w3.org/1999/xhtml">
<xsl:output method="html" encoding="UTF-8" indent="yes"/>
<xsl:template match="/">
<html lang="vi"><head><meta charset="utf-8"/><meta name="viewport" content="width=device-width,initial-scale=1"/><meta name="robots" content="noindex,follow"/><title>Sitemap</title>
<style>
body{margin:0;font:14px/1.5 system-ui,sans-serif;color:#1f2933;background:#f5f7f9}
header{background:#1a597b;color:#fff;padding:24px 32px}h1{margin:0 0 4px;font-size:22px}header p{margin:0;opacity:.85}
main{padding:24px 32px}input{width:100%;max-width:360px;padding:8px 12px;border:1px solid #cbd2d9;border-radius:6px;margin-bottom:16px;font:inherit}
table{width:100%;border-collapse:collapse;background:#fff;border-radius:8px;overflow:hidden;box-shadow:0 1px 3px rgba(0,0,0,.08)}
th,td{padding:10px 14px;text-align:left;border-bottom:1px solid #e4e7eb;vertical-align:top}th{background:#eef2f5;font-weight:600;white-space:nowrap}
tr:hover td{background:#f9fbfc}a{color:#1a597b;text-decoration:none;word-break:break-all}a:hover{color:#f26251;text-decoration:underline}
.n{text-align:right;white-space:nowrap}.t{white-space:nowrap;color:#52606d}
</style></head><body>
<xsl:choose>
<xsl:when test="s:sitemapindex">
<header><h1>Sitemap</h1><p><strong><xsl:value-of select="count(s:sitemapindex/s:sitemap)"/></strong> sitemap con</p></header>
<main><table><thead><tr><th>#</th><th>Sitemap</th><th>Cập nhật</th></tr></thead><tbody>
<xsl:for-each select="s:sitemapindex/s:sitemap"><tr>
<td class="t"><xsl:value-of select="position()"/></td>
<td><a href="{s:loc}"><xsl:value-of select="s:loc"/></a></td>
<td class="t"><xsl:value-of select="substring(s:lastmod,1,10)"/><xsl:text> </xsl:text><xsl:value-of select="substring(s:lastmod,12,5)"/></td>
</tr></xsl:for-each></tbody></table></main>
</xsl:when>
<xsl:otherwise>
<header><h1>Sitemap</h1><p>Tổng cộng <strong><xsl:value-of select="count(s:urlset/s:url)"/></strong> URL</p></header>
<main><input type="search" placeholder="Lọc URL…" oninput="var v=this.value.toLowerCase();document.querySelectorAll('tbody tr').forEach(function(r){r.style.display=r.textContent.toLowerCase().indexOf(v)&lt;0?'none':''})"/>
<table><thead><tr><th>#</th><th>URL</th><th class="n">Ảnh</th><th class="n">Ngôn ngữ</th><th>Ưu tiên</th><th>Cập nhật</th></tr></thead><tbody>
<xsl:for-each select="s:urlset/s:url"><tr>
<td class="t"><xsl:value-of select="position()"/></td>
<td><a href="{s:loc}"><xsl:value-of select="s:loc"/></a></td>
<td class="n"><xsl:value-of select="count(image:image)"/></td>
<td class="n"><xsl:value-of select="count(xhtml:link)"/></td>
<td class="t"><xsl:value-of select="s:priority"/></td>
<td class="t"><xsl:value-of select="substring(s:lastmod,1,10)"/><xsl:text> </xsl:text><xsl:value-of select="substring(s:lastmod,12,5)"/></td>
</tr></xsl:for-each></tbody></table></main>
</xsl:otherwise></xsl:choose>
</body></html></xsl:template></xsl:stylesheet>`;
