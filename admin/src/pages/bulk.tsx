import { useRef, useState } from "react";
import { AiIcon, Button, Card, Checkbox, EmptyState, Input, PageHeader, Select, Textarea, api, notify, useAdminRoute, useAi } from "@ecomcx/ecomweb-admin-sdk";
import { META_KEY } from "../../../frontend/lib/settings";
import { extract } from "../../../frontend/lib/text";
import { API, Counter, Loading, Pending, SEO_AI, ScoreBadge, useContentTypes } from "../ui";
import { t } from "../i18n";
import { useSeoQuery } from "../requests";
import { aiChangeBase, bulkUpdate, remainingBulkEdit, seoOf, type Edit, type PostVersion } from "../bulk-draft";
import { isConflict } from "../settings-draft";

interface Row extends PostVersion { id: number; type: string; title: string; slug: string; status: string; link: string }
interface ListResponse { result: { items: Row[]; total: number; page: number; totalPages: number } }
type Draft = { base: PostVersion; edit: Edit; conflict?: boolean };

const STATUS: Record<string, string> = { publish: t("bulk.published"), draft: t("bulk.draft"), pending: t("bulk.pending"), scheduled: t("bulk.scheduled"), private: t("bulk.private") };

export function BulkPage() {
  const { postTypes } = useContentTypes();
  // Opened from the content list or the command palette: ?type=product&filter=noKeyword
  const route = useAdminRoute();
  const [type, setType] = useState(() => /^[a-z][a-z0-9_-]{0,31}$/.test(route.query.type ?? "") ? route.query.type! : "post");
  const [status, setStatus] = useState("publish");
  const [filter, setFilter] = useState(() => ["noDescription", "noKeyword", "low"].includes(route.query.filter ?? "") ? route.query.filter! : "");
  const [search, setSearch] = useState("");
  const [q, setQ] = useState("");
  const [page, setPage] = useState(1);
  const [edits, setEdits] = useState<Record<number, Draft>>({});
  const [saving, setSaving] = useState(false);
  const inFlight = useRef(false);
  // Lọc ở server: bộ lọc (chưa có mô tả, điểm thấp…) áp dụng cho mọi trang kết quả, không chỉ trang đang xem
  const list = useSeoQuery<ListResponse>(`${API}/bulk?type=${encodeURIComponent(type)}&status=${status}&filter=${filter}&search=${encodeURIComponent(q)}&page=${page}`);
  const { data, reload } = list;
  const dirty = Object.keys(edits).length;

  const value = (r: Row): Edit => {
    const s = seoOf(edits[r.id]?.base ?? r);
    return { title: s.title ?? "", description: s.description ?? "", keywords: (s.focusKeywords ?? []).join(", "), noindex: !!s.robots?.noindex, ...edits[r.id]?.edit };
  };
  const edit = (row: Row, patch: Edit) => setEdits((all) => {
    const draft = all[row.id] ?? { base: row, edit: {} };
    return { ...all, [row.id]: { ...draft, edit: { ...draft.edit, ...patch } } };
  });
  async function refreshConflict(id: number) {
    if (inFlight.current) return;
    try {
      const base = await api.get<Row>(`/admin/posts/${id}`);
      setEdits((all) => all[id]?.conflict ? { ...all, [id]: { ...all[id], base, conflict: false } } : all);
    } catch (error) { notify.error((error as Error).message); }
  }
  const rows = data?.result.items ?? [];

  // AI của core (cần quyền "ai", bật ở Cài đặt › AI): điền mô tả SEO từ nội dung bài; kết quả vào ô sửa, chỉ lưu khi bấm Lưu
  const ai = useAi();
  const [aiRow, setAiRow] = useState<string | null>(null); // "all" hoặc "<id>:<trường>" — mỗi nút tự quay, không kéo cả dòng
  async function aiField(r: Row, field: "title" | "description" | "keywords") {
    const post = await api.get<{ content?: unknown }>(`/admin/posts/${r.id}`);
    const text = `${r.title}\n\n${extract(post.content as any).text}`.slice(0, 6000);
    if (field === "keywords") edit(r, { keywords: (await ai.ask("Suggest 3 to 5 SEO focus keywords for this page, in the page language. One line, comma separated, no numbering, no quotes. Most important first.", text)).trim().replace(/\n/g, ", ") });
    else edit(r, { [field]: (await ai.run(field === "title" ? "title" : "seo_description", text, SEO_AI)).trim().replace(/^["“]|["”]$/g, "") });
  }
  async function aiOne(r: Row, field: "title" | "description" | "keywords" = "description") {
    setAiRow(`${r.id}:${field}`);
    try { await aiField(r, field); } catch (e) { notify.error((e as Error).message); } finally { setAiRow(null); }
  }
  // Điền hàng loạt: gom thành MỘT changeset (core xem / áp dụng / hoàn tác được), không lưu từng dòng
  const [review, setReview] = useState<{ id: number; items: Array<{ title: string; description: string; keywords: string }> } | null>(null);
  const [applying, setApplying] = useState(false);
  async function aiMissing() {
    setAiRow("all");
    const items: Array<{ kind: string; target: string; label: string; after: unknown; base: ReturnType<typeof aiChangeBase> }> = [];
    const shown: Array<{ title: string; description: string; keywords: string }> = [];
    try {
      // Bài thiếu mô tả HOẶC từ khoá chính: điền cả hai; từ khoá có trước để mô tả dùng được
      for (const r of rows.filter((x) => !value(x).description || !value(x).keywords).slice(0, 10)) {
        const post = await api.get<Row & { content?: unknown }>(`/admin/posts/${r.id}`);
        const text = `${post.title}\n\n${extract(post.content as any).text}`.slice(0, 6000);
        const cur = { description: seoOf(post).description, keywords: seoOf(post).focusKeywords?.join(", "), ...edits[r.id]?.edit };
        const seo = seoOf(post);
        let keywords = "";
        if (!cur.keywords) keywords = (await ai.ask("Suggest 3 to 5 SEO focus keywords for this page, in the page language. One line, comma separated, no numbering, no quotes. Most important first.", text)).trim().replace(/\n/g, ", ");
        const kws = keywords ? [...new Set(keywords.split(",").map((x) => x.trim()).filter(Boolean))].slice(0, 5) : undefined;
        const description = cur.description ? "" : (await ai.run("seo_description", text, SEO_AI)).trim().replace(/^["“]|["”]$/g, "");
        if (!description && !kws) continue;
        items.push({ kind: "post.update", target: String(r.id), label: r.title || `#${r.id}`, base: aiChangeBase(post), after: { meta: { [META_KEY]: { ...seo, ...(description ? { description } : {}), ...(kws ? { focusKeywords: kws } : {}) } } } });
        shown.push({ title: r.title || `#${r.id}`, description, keywords: kws?.join(", ") ?? "" });
      }
      if (items.length) {
        const cs = await api.post<{ id: number }>("/admin/changesets", { title: t("bulk.ai_changeset_title"), source: "plugin:ecomcx-seo", items });
        setReview({ id: cs.id, items: shown });
      }
    }
    catch (e) { notify.error((e as Error).message); } finally { setAiRow(null); if (items.length) notify.success(t("bulk.ai_done", { count: items.length })); }
  }
  async function decide(apply: boolean) {
    if (!review) return;
    setApplying(true);
    try {
      const result = await api.post<{ items?: Array<{ label: string; status: string; error?: string }> }>(
        `/admin/changesets/${review.id}/${apply ? "apply" : "reject"}`, {});
      const failures = apply ? result.items?.filter((item) => item.status === "failed") ?? [] : [];
      if (failures.length) notify.error(t("bulk.ai_apply_failed", { rows: failures.map((item) => item.label).join(", ") }));
      else notify.success(apply ? t("bulk.ai_applied") : t("bulk.ai_rejected"));
      setReview(null); reload();
    } catch (e) { notify.error((e as Error).message); } finally { setApplying(false); }
  }

  function guard(fn: () => void) {
    if (inFlight.current) return;
    if (dirty && !confirm(t("bulk.discard_unsaved_changes"))) return;
    setEdits({}); fn();
  }
  async function saveAll() {
    if (inFlight.current) return;
    inFlight.current = true;
    setSaving(true);
    let ok = 0;
    const failed: number[] = [];
    try {
      for (const [idText, draft] of Object.entries(edits)) {
        if (draft.conflict) continue;
        const id = Number(idText);
        try {
          const saved = await api.put<Row>(`/admin/posts/${id}`, bulkUpdate(draft.base, draft.edit));
          ok++;
          setEdits((all) => {
            const current = all[id];
            if (!current) return all;
            const next = { ...all };
            const pending = remainingBulkEdit(draft.edit, current.edit);
            if (Object.keys(pending).length) next[id] = { base: saved, edit: pending };
            else delete next[id];
            return next;
          });
        } catch (error) {
          if (isConflict(error)) setEdits((all) => all[id] ? { ...all, [id]: { ...all[id], conflict: true } } : all);
          else failed.push(id);
        }
      }
      if (failed.length) notify.error(t("bulk.couldn_t_save_posts", { count: failed.length, failed: failed.map((id) => `#${id}`).join(", ") }));
      if (ok) { notify.success(t("bulk.saved_posts", { ok })); reload(); }
    } finally {
      inFlight.current = false;
      setSaving(false);
    }
  }

  return (
    <>
      <PageHeader title={t("bulk.bulk_seo_editor")} description={t("bulk.quickly_edit_seo_titles_descriptions")}
        actions={<Button variant="primary" loading={saving} disabled={!Object.values(edits).some((draft) => !draft.conflict)} onClick={saveAll}>{dirty ? t("bulk.save_posts", { dirty }) : t("common.save_changes")}</Button>} />
      {review && (
        <Card title={t("bulk.ai_review_title", { count: review.items.length })}>
          <ul style={{ margin: "0 0 12px", paddingLeft: 18 }}>
            {review.items.map((x, i) => <li key={i}><strong>{x.title}</strong>{x.keywords && <> — <em>{x.keywords}</em></>}{x.description && <>: {x.description}</>}</li>)}
          </ul>
          <div className="ecx-flex">
            <Button variant="primary" loading={applying} onClick={() => void decide(true)}>{t("bulk.ai_apply")}</Button>
            <Button variant="secondary" disabled={applying} onClick={() => void decide(false)}>{t("bulk.ai_reject")}</Button>
          </div>
        </Card>
      )}
      <Card>
        <div className="ecx-flex" style={{ marginBottom: 12, flexWrap: "wrap" }}>
          <div style={{ width: 160, maxWidth: "100%" }}><Select value={type} onChange={(e) => { const v = e.target.value; guard(() => { setType(v); setPage(1); }); }}
            options={postTypes.map((p) => ({ value: p.name, label: p.label }))} /></div>
          <div style={{ width: 150, maxWidth: "100%" }}><Select value={status} onChange={(e) => { const v = e.target.value; guard(() => { setStatus(v); setPage(1); }); }}
            options={[{ value: "all", label: t("bulk.all_statuses") }, ...Object.entries(STATUS).map(([value, label]) => ({ value, label }))]} /></div>
          <div style={{ width: 200, maxWidth: "100%" }}><Select value={filter} onChange={(e) => { const v = e.target.value; guard(() => { setFilter(v); setPage(1); }); }}
            options={[{ value: "", label: t("bulk.all_posts") }, { value: "noDescription", label: t("bulk.no_seo_description") }, { value: "noKeyword", label: t("bulk.no_keyword_yet") }, { value: "low", label: t("bulk.score_below_50") }]} /></div>
          <span className="ecx-spacer" />
          {ai.enabled && <Button icon={<AiIcon />} variant="secondary" loading={aiRow === "all"} onClick={() => void aiMissing()}>{t("bulk.ai_fill_missing")}</Button>}
          <div style={{ width: 220, maxWidth: "100%" }}><Input value={search} placeholder={t("bulk.search_posts")} onChange={(e) => setSearch(e.target.value)}
            onKeyDown={(e) => { if (e.key === "Enter") guard(() => { setQ(search); setPage(1); }); }} /></div>
        </div>
        {!data ? <Pending q={list} /> : rows.length === 0 ? <EmptyState title={t("bulk.no_matching_posts")} /> : (
          <div style={{ overflowX: "auto" }}>
            <table className="ecx-table">
              <thead><tr>
                <th style={{ width: 56 }}>{t("bulk.score")}</th><th style={{ minWidth: 200 }}>{t("bulk.posts")}</th>
                <th style={{ minWidth: 260 }}>{t("common.seo_title")}</th><th style={{ minWidth: 300 }}>{t("common.seo_description")}</th>
                <th style={{ minWidth: 180 }}>{t("bulk.focus_keyword")}</th><th style={{ width: 80 }}>noindex</th>
              </tr></thead>
              <tbody>
                {rows.map((r) => {
                  const v = value(r);
                  const changed = !!edits[r.id];
                  return (
                    <tr key={r.id} style={changed ? { background: "var(--app-accent-soft)" } : undefined}>
                      <td><ScoreBadge score={seoOf(r).score} size="sm" /></td>
                      <td>
                        <a className="ecx-link" href={`#/content/${r.type}/${r.id}`}><strong>{r.title || t("bulk.no_title")}</strong></a>
                        <div className="ecx-muted ecx-trunc" style={{ maxWidth: 240 }}>{r.link}</div>
                        {edits[r.id]?.conflict && <div role="alert">
                          <div>{t("bulk.row_conflict")}</div>
                          <Button size="sm" variant="secondary" disabled={saving} onClick={() => void refreshConflict(r.id)}>{t("bulk.refresh_conflict")}</Button>
                        </div>}
                        {r.status !== "publish" && <div className="ecx-muted">{STATUS[r.status] ?? r.status}</div>}
                      </td>
                      <td>
                        <Input value={v.title} placeholder={r.title} onChange={(e) => edit(r, { title: e.target.value })} />
                        <Counter value={v.title || r.title} min={30} max={60} />
                        {ai.enabled && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={aiRow === `${r.id}:title`} onClick={() => void aiOne(r, "title")}>{t("bulk.ai_fill")}</Button>}
                      </td>
                      <td>
                        <Textarea rows={2} value={v.description} onChange={(e) => edit(r, { description: e.target.value })} />
                        <Counter value={v.description ?? ""} min={120} max={160} />
                        {ai.enabled && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={aiRow === `${r.id}:description`} onClick={() => void aiOne(r)}>{t("bulk.ai_fill")}</Button>}
                      </td>
                      <td>
                        <Input value={v.keywords} placeholder={t("bulk.comma_separated")} onChange={(e) => edit(r, { keywords: e.target.value })} />
                        {ai.enabled && <Button icon={<AiIcon />} size="sm" variant="ghost" loading={aiRow === `${r.id}:keywords`} onClick={() => void aiOne(r, "keywords")}>{t("bulk.ai_fill")}</Button>}
                      </td>
                      <td><Checkbox checked={!!v.noindex} onChange={(c) => edit(r, { noindex: c })} /></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        {data && data.result.totalPages > 1 && (
          <div className="ecx-flex" style={{ marginTop: 12, justifyContent: "flex-end" }}>
            <Button size="sm" variant="secondary" disabled={page <= 1} aria-label={t("ui.previous_page")} onClick={() => guard(() => setPage(page - 1))}>‹</Button>
            <span className="ecx-muted">{t("common.page", { page, totalPages: data.result.totalPages })}</span>
            <Button size="sm" variant="secondary" disabled={page >= data.result.totalPages} aria-label={t("ui.next_page")} onClick={() => guard(() => setPage(page + 1))}>›</Button>
          </div>
        )}
      </Card>
    </>
  );
}
