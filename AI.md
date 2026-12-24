# Ecomcx SEO — guide for AI

All-in-one SEO for Ecomweb. Each feature group is a module switched on/off in **SEO › Dashboard**.

## What it outputs on the website
- `<title>`, meta description, canonical, robots, Open Graph and X/Twitter tags (filter `document.metadata`), from per-type templates (`%title%`, `%sep%`, `%sitename%`, `%excerpt%`, `%category%`, `%currentyear%`…) or the post's own SEO box.
- One JSON-LD `@graph` (Organization/Person, WebSite, WebPage, Article, BreadcrumbList + per-post schema such as FAQ, HowTo, Product, Event, LocalBusiness) at `body.end`.
- GA4 / Tag Manager in `head`, `robots.txt`, `/llms.txt`, `/news-sitemap.xml`, `/video-sitemap.xml`, `/indexnow-key.txt`.
- Per-post SEO data for the website: `post.extra.ecxSeo`.

## Shortcodes (for pages)
| Shortcode | Shows |
|---|---|
| `[ecx_breadcrumbs]` | Breadcrumbs (matches the BreadcrumbList schema) |
| `[ecx_toc levels="2,3" title="Contents"]` | Table of contents from headings |
| `[ecx_faq]` | Questions of the post's FAQ schema |
| `[ecx_contact_info show="name,address,phone,email,hours,map"]` | Contact info from Local SEO settings |
| `[ecx_html_sitemap types="page,post" limit="200"]` | Human-readable sitemap page |

## SEO knowledge
Bundled skills (`skills/`, read on demand): `seo-writing` (attached to writing tasks), `seo-keyword-research`, `seo-technical`, `seo-structured-data`, `seo-internal-links`, `seo-local`, `seo-ecommerce`, `seo-multilingual`, `seo-url-migration`, `seo-content-refresh`. Each separates what Google documents, how this plugin scores, and general practice, and lists its sources with the date read. The editor scores posts 0–100; that score is the plugin's own, not Google's.

## Reading SEO data from the assistant
Read-only views the CMS assistant finds through its plugin functions (permissions match the screens): `ai/overview` (health), `ai/issues` (posts by problem, with totals and paging), `ai/post` (score, failed criteria, values given to Google), `ai/conflicts` (same keyword/title/description), `ai/links` (internal link suggestions), `ai/not-found` (404), `ai/redirects` (rules, loops, chains). Search Console numbers: `analytics/summary`, `analytics/top`, `analytics/keyword`.

## Changing SEO data
The assistant cannot change SEO fields, redirects or title templates from the chat yet: the core does not let a plugin register those actions. To fill missing descriptions and focus keywords, use SEO › Bulk edit › the AI button: it covers every post matching the filter and creates change sets to review, then apply or reject.

## Do / don't
- Do let the plugin own meta tags and JSON-LD; code themes should not print their own `<title>`/description/JSON-LD or BreadcrumbList when it is active.
- Do use `[ecx_contact_info]` instead of retyping address/phone when Local SEO is filled.
- Don't create redirects or sitemaps by hand; use SEO › Redirects and the sitemap settings.
