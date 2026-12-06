import type { SeoSettings } from "./settings";

export type Entry = { url: string; lastModified?: string | Date; priority?: number; changeFrequency?: string; images?: string[]; alternates?: { languages?: Record<string, string> }; group: string };

const DEFAULT_PER_PAGE = 200;
export const sitemapPerPage = (s: SeoSettings | undefined) => Math.min(5000, Math.max(50, Math.floor(Number(s?.sitemap?.perPage)) || DEFAULT_PER_PAGE));

/** post, page first (as Rank Math lists them), then every other type or taxonomy by name. */
const groupOrder = (a: string, b: string) => {
  const rank = (g: string) => (g === "post" ? 0 : g === "page" ? 1 : 2);
  return rank(a) - rank(b) || a.localeCompare(b);
};

export function chunks(entries: Entry[], per: number) {
  const byGroup = new Map<string, Entry[]>();
  for (const e of entries) byGroup.set(e.group, [...(byGroup.get(e.group) ?? []), e]);
  return [...byGroup.keys()].sort(groupOrder).flatMap((group) => {
    const all = byGroup.get(group)!;
    return Array.from({ length: Math.ceil(all.length / per) }, (_, i) => ({ group, page: i + 1, entries: all.slice(i * per, (i + 1) * per) }));
  });
}

export const latest = (entries: Entry[]) => entries.map((e) => (e.lastModified ? Date.parse(String(e.lastModified)) : NaN)).filter((n) => !Number.isNaN(n)).sort((a, b) => b - a)[0];

