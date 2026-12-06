import { META_KEY, type PostSeo } from "../../frontend/lib/settings";

export type Edit = Pick<PostSeo, "title" | "description"> & { keywords?: string; noindex?: boolean };
export type PostVersion = { updatedAt: string; meta?: Record<string, unknown> | null };

export const seoOf = (row: PostVersion): PostSeo => (row.meta?.[META_KEY] ?? {}) as PostSeo;

export function bulkUpdate(base: PostVersion, edit: Edit) {
  const next = { ...seoOf(base) };
  if (edit.title !== undefined) next.title = edit.title.trim() || undefined;
  if (edit.description !== undefined) next.description = edit.description.trim() || undefined;
  if (edit.keywords !== undefined) next.focusKeywords = [...new Set(edit.keywords.split(",").map((x) => x.trim()).filter(Boolean))].slice(0, 5);
  if (edit.noindex !== undefined) next.robots = { ...next.robots, noindex: edit.noindex };
  return { baseUpdatedAt: base.updatedAt, meta: { [META_KEY]: next } };
}

export function remainingBulkEdit(submitted: Edit, current: Edit): Edit {
  return Object.fromEntries(Object.entries(current).filter(([key, value]) => submitted[key as keyof Edit] !== value));
}

export function aiChangeBase(post: PostVersion) {
  return { updatedAt: post.updatedAt, fields: { meta: { [META_KEY]: post.meta?.[META_KEY] ?? null } } };
}
