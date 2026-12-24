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

## SEO in the CMS chat (needs CMS 1.60.0)
The CMS assistant uses these actions directly. Each one is hidden from people without the right; with AI off there is no chat.

| Action | What it does | Right |
|---|---|---|
| `ecomcx-seo.overview` | counts of SEO problems | `ecx_seo_edit` |
| `ecomcx-seo.issues` | posts by problem, with totals and paging | `ecx_seo_edit` |
| `ecomcx-seo.post-detail` | one post's score, failed checks, values given to Google | `ecx_seo_edit` |
| `ecomcx-seo.conflicts` | same keyword, title or description | `ecx_seo_edit` |
| `ecomcx-seo.link-ideas` | internal link suggestions | `ecx_seo_edit` |
| `ecomcx-seo.404-list` | broken addresses by visits | `ecx_seo_404` |
| `ecomcx-seo.redirects-list` | redirect rules, loops, chains | `ecx_seo_redirects` |
| `ecomcx-seo.seo-edit` | propose SEO title, description, keywords, hide from search (up to 200 posts) | `ecx_seo_edit` |
| `ecomcx-seo.redirect-edit` | propose creating, changing or turning off redirects | `ecx_seo_redirects` |
| `ecomcx-seo.title-template` | propose a title or description pattern for a content type | `ecx_seo_settings` |

Post data also follows the post rights (`edit_{type}`, `edit_others_{type}`). Search Console numbers: `analytics/summary`, `analytics/top`, `analytics/keyword`.

The three changing actions save nothing: they make a change set that someone with the right to apply reviews, applies or rejects, and can undo. They also need the CMS rights to create and apply change sets.

To fill many missing descriptions and focus keywords at once, SEO › Bulk edit › the AI button still covers every post matching the filter.

## Do / don't
- Do let the plugin own meta tags and JSON-LD; code themes should not print their own `<title>`/description/JSON-LD or BreadcrumbList when it is active.
- Do use `[ecx_contact_info]` instead of retyping address/phone when Local SEO is filled.
- Don't write redirect rules or sitemaps in theme code; use SEO › Redirects (or `redirect-edit` in the chat) and the sitemap settings.
- In answers use everyday words ("hidden from search engines"), not field names or problem codes.
