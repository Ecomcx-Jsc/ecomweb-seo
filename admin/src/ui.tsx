import { useEffect, useId, useLayoutEffect, useRef, useState, type ReactNode, type FocusEvent, type KeyboardEvent } from "react";
import { Badge, Button, Checkbox, EmptyState, Input, MediaPicker, Select, Spinner, StickyActionBar, Textarea, api, notify, useUnsavedGuard, type CmsAdmin } from "@ecomcx/ecomweb-admin-sdk";
import type { ImageRef, Robots } from "../../frontend/lib/settings";
import { VARIABLES } from "../../frontend/lib/vars";
import { t } from "./i18n";
import { RequestTimeout, useSeoQuery } from "./requests";
import { isConflict, rebaseSettings, settingsPatch, type AdminSeoSettings } from "./settings-draft";

export const API = "/plugins/ecomcx-seo";
// Slot AI "seo.meta": core ghép kỹ năng SEO (skills/seo-writing.md) vào lời nhắc
export const SEO_AI = { slot: "seo.meta" } as const;

// ------------------------------------------------------------------ biểu tượng (SVG nhỏ, không phụ thuộc thư viện)
const svg = (d: ReactNode, size = 16) => <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" strokeLinejoin="round" aria-hidden>{d}</svg>;
export const Icon = {
  check: (s?: number) => svg(<polyline points="20 6 9 17 4 12" />, s),
  warn: (s?: number) => svg(<><path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z" /><line x1="12" y1="9" x2="12" y2="13" /><line x1="12" y1="17" x2="12.01" y2="17" /></>, s),
  x: (s?: number) => svg(<><line x1="18" y1="6" x2="6" y2="18" /><line x1="6" y1="6" x2="18" y2="18" /></>, s),
  info: (s?: number) => svg(<><circle cx="12" cy="12" r="10" /><line x1="12" y1="16" x2="12" y2="12" /><line x1="12" y1="8" x2="12.01" y2="8" /></>, s),
  plus: (s?: number) => svg(<><line x1="12" y1="5" x2="12" y2="19" /><line x1="5" y1="12" x2="19" y2="12" /></>, s),
  trash: (s?: number) => svg(<><polyline points="3 6 5 6 21 6" /><path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6" /></>, s),
  external: (s?: number) => svg(<><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6" /><polyline points="15 3 21 3 21 9" /><line x1="10" y1="14" x2="21" y2="3" /></>, s),
  desktop: (s?: number) => svg(<><rect x="2" y="3" width="20" height="14" rx="2" /><line x1="8" y1="21" x2="16" y2="21" /><line x1="12" y1="17" x2="12" y2="21" /></>, s),
  mobile: (s?: number) => svg(<><rect x="5" y="2" width="14" height="20" rx="2" /><line x1="12" y1="18" x2="12.01" y2="18" /></>, s),
  chevron: (s?: number) => svg(<polyline points="6 9 12 15 18 9" />, s),
  star: (s?: number) => svg(<polygon points="12 2 15.1 8.3 22 9.3 17 14.1 18.2 21 12 17.8 5.8 21 7 14.1 2 9.3 8.9 8.3 12 2" />, s),
};

// ------------------------------------------------------------------ điểm SEO

export function ScoreBadge({ score, size = "md" }: { score?: number | null; size?: "sm" | "md" | "lg" }) {
  const cls = score == null ? "none" : score >= 80 ? "good" : score >= 50 ? "ok" : "bad";
  return <span className={`ecx-score ecx-score-${cls} ecx-score-${size}`} title={t("ui.seo_score")}>{score == null ? "–" : score}{size === "lg" && score != null && <small>/100</small>}</span>;
}

export function StatusIcon({ status }: { status: "pass" | "warning" | "fail" | "info" }) {
  return <span className={`ecx-status ecx-status-${status}`}>{status === "pass" ? Icon.check(14) : status === "fail" ? Icon.x(14) : status === "info" ? Icon.info(14) : Icon.warn(14)}</span>;
}

/** Đếm ký tự + thanh độ dài (xanh khi trong khoảng khuyến nghị). */
export function Counter({ value, min, max }: { value: string; min: number; max: number }) {
  const n = value.length;
  const tone = n === 0 ? "none" : n < min ? "ok" : n <= max ? "good" : "bad";
  return (
    <span className="ecx-counter">
      <span className={`ecx-counter-bar ecx-${tone}`} style={{ width: `${Math.min(100, (n / max) * 100)}%` }} />
      <span className="ecx-counter-text">{t("ui.characters", { n, max })}</span>
    </span>
  );
}

/** Ô nhập mẫu có nút chèn biến (%title%, %sep%…). */
export function TemplateInput({ value, onChange, multiline, placeholder }: { value: string; onChange(v: string): void; multiline?: boolean; placeholder?: string }) {
  const [open, setOpen] = useState(false);
  const input = useRef<HTMLInputElement | HTMLTextAreaElement | null>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  const initialItem = useRef(0);
  const caret = useRef<number | null>(null);
  const id = useId();
  const focusItem = (index: number) => menu.current?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]')[index]?.focus();
  useLayoutEffect(() => {
    if (open) focusItem(initialItem.current);
  }, [open]);
  useLayoutEffect(() => {
    if (caret.current === null) return;
    input.current?.focus();
    input.current?.setSelectionRange(caret.current, caret.current);
    caret.current = null;
  }, [value]);

  function show(index: number) {
    initialItem.current = index;
    if (open) focusItem(index);
    else setOpen(true);
  }

  function close() {
    setOpen(false);
    trigger.current?.focus();
  }

  function insert(name: string) {
    const pos = input.current?.selectionStart ?? value.length;
    const before = value.slice(0, pos);
    const left = before + (pos > 0 && !/\s$/.test(before) ? " " : "") + name;
    caret.current = left.length;
    const next = left + value.slice(input.current?.selectionEnd ?? pos);
    input.current?.focus();
    if (next === value) {
      input.current?.setSelectionRange(left.length, left.length);
      caret.current = null;
    }
    onChange(next);
    setOpen(false);
  }

  function onMenuKey(event: KeyboardEvent<HTMLDivElement>) {
    const buttons = [...event.currentTarget.querySelectorAll<HTMLButtonElement>('[role="menuitem"]')];
    const index = buttons.indexOf(event.target as HTMLButtonElement);
    if (event.key === "Escape") { event.preventDefault(); event.stopPropagation(); close(); }
    if (event.key === "Tab") { close(); return; }
    const next = { ArrowDown: (index + 1) % buttons.length, ArrowUp: (index + buttons.length - 1) % buttons.length,
      Home: 0, End: buttons.length - 1 }[event.key];
    if (next !== undefined) { event.preventDefault(); buttons[next]?.focus(); }
  }

  function onBlur(event: FocusEvent<HTMLDivElement>) {
    if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false);
  }

  return (
    <div className="ecx-tpl" onBlur={onBlur}>
      {multiline ? <Textarea ref={(el) => { input.current = el; }} rows={2} value={value} placeholder={placeholder} onChange={(e) => onChange(e.target.value)} />
        : <Input ref={(el) => { input.current = el; }} value={value} placeholder={placeholder} onChange={(e) => onChange(e.target.value)} />}
      <button ref={trigger} type="button" className="ecx-tpl-btn" aria-label={t("ui.insert_variable")} title={t("ui.insert_variable")}
        aria-haspopup="menu" aria-expanded={open} aria-controls={open ? id : undefined}
        onClick={() => open ? close() : show(0)} onKeyDown={(event) => {
          if (event.key === "ArrowDown" || event.key === "ArrowUp") {
            event.preventDefault();
            show(event.key === "ArrowUp" ? VARIABLES.length - 1 : 0);
          }
          if (event.key === "Escape" && open) { event.preventDefault(); event.stopPropagation(); close(); }
        }}>%</button>
      {open && (
        <div ref={menu} id={id} className="ecx-tpl-menu" role="menu" aria-label={t("ui.insert_variable")} onKeyDown={onMenuKey}>
          {VARIABLES.map((v) => (
            <button key={v.name} type="button" role="menuitem" tabIndex={-1} onClick={() => insert(v.name === "%customfield(key)%" ? "%customfield()%" : v.name)}>
              <code>{v.name}</code><span>{t(v.description)}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

/** Chọn robots: noindex, nofollow… (null = dùng mặc định). */
export function RobotsField({ value, onChange, allowDefault, defaultLabel }: { value: Robots | null | undefined; onChange(v: Robots | null): void; allowDefault?: boolean; defaultLabel?: string }) {
  const custom = value != null;
  const r = value ?? {};
  const set = (k: keyof Robots, v: boolean) => onChange({ ...r, [k]: v });
  return (
    <div className="ecx-robots">
      {allowDefault && <Checkbox checked={!custom} onChange={(v) => onChange(v ? null : {})} label={defaultLabel ?? t("ui.use_default_settings")} />}
      {(!allowDefault || custom) && (
        <div className="ecx-robots-grid">
          <Checkbox checked={!!r.noindex} onChange={(v) => set("noindex", v)} label={t("ui.no_index_noindex")} description={t("ui.hide_the_page_from_search")} />
          <Checkbox checked={!!r.nofollow} onChange={(v) => set("nofollow", v)} label={t("ui.don_t_follow_links_nofollow")} />
          <Checkbox checked={!!r.noarchive} onChange={(v) => set("noarchive", v)} label={t("ui.don_t_cache_noarchive")} />
          <Checkbox checked={!!r.nosnippet} onChange={(v) => set("nosnippet", v)} label={t("ui.no_snippet_nosnippet")} />
          <Checkbox checked={!!r.noimageindex} onChange={(v) => set("noimageindex", v)} label={t("ui.don_t_index_images_noimageindex")} />
        </div>
      )}
    </div>
  );
}

export function ImageField({ value, onChange }: { value: ImageRef | undefined; onChange(v: ImageRef): void }) {
  return <MediaPicker value={value?.url ? { id: value.id ?? 0, url: value.url } : null} onChange={(m) => onChange(m ? { id: m.id, url: m.url, ...(m as any).width ? { width: (m as any).width, height: (m as any).height } : {} } : null)} />;
}

/** Danh sách chuỗi (mỗi dòng một giá trị). */
export function LinesInput({ value, onChange, placeholder, rows = 4 }: { value: string[] | undefined; onChange(v: string[]): void; placeholder?: string; rows?: number }) {
  const [text, setText] = useState((value ?? []).join("\n"));
  useEffect(() => { setText((value ?? []).join("\n")); }, [JSON.stringify(value ?? [])]);
  return <Textarea rows={rows} value={text} placeholder={placeholder} onChange={(e) => { setText(e.target.value); onChange(e.target.value.split("\n").map((x) => x.trim()).filter(Boolean)); }} />;
}

/** Danh sách số (ID), cách nhau dấu phẩy. */
export function IdsInput({ value, onChange, placeholder }: { value: number[] | undefined; onChange(v: number[]): void; placeholder?: string }) {
  const [text, setText] = useState((value ?? []).join(", "));
  return <Input value={text} placeholder={placeholder} onChange={(e) => { setText(e.target.value); onChange(e.target.value.split(/[,\s]+/).map(Number).filter((n) => Number.isInteger(n) && n > 0)); }} />;
}

type FieldProps = { label: ReactNode; help?: ReactNode; error?: ReactNode; children: ReactNode };

function LabeledControl({ label, help, error, children, horizontal = false }: FieldProps & { horizontal?: boolean }) {
  const id = useId();
  const labelRef = useRef<HTMLLabelElement>(null);
  const control = useRef<HTMLDivElement>(null);
  const note = error ?? help;
  useLayoutEffect(() => {
    const box = control.current;
    const caption = labelRef.current;
    if (!box || !caption) return;
    const fields = [...box.querySelectorAll<HTMLElement>(
      'input:not([type="hidden"]):not([type="checkbox"]):not([type="radio"]), select, textarea, [role="combobox"], button[aria-haspopup="dialog"]',
    )].filter((el) => !el.closest("[data-seo-field]") || el.closest("[data-seo-field]") === box);
    const field = fields.find((el) => !el.hasAttribute("aria-label") && !el.hasAttribute("aria-labelledby") &&
      !(el as HTMLInputElement).labels?.length) ?? fields.find((el) => el.id === caption.htmlFor);
    if (!field) { caption.removeAttribute("for"); return; }
    field.id ||= id + "-control";
    caption.htmlFor = field.id;
    if (note) {
      const descriptions = new Set(field.getAttribute("aria-describedby")?.split(/\s+/).filter(Boolean));
      descriptions.add(id + "-note");
      field.setAttribute("aria-describedby", [...descriptions].join(" "));
    }
  });
  return (
    <div className={horizontal ? "ecx-row" : "ecx-field"}>
      <div className={horizontal ? "ecx-row-label" : "ecx-field-label"}>
        <label ref={labelRef}>{label}</label>
        {note && <small id={id + "-note"}>{note}</small>}
      </div>
      <div ref={control} data-seo-field className={horizontal ? "ecx-row-control" : undefined}>{children}</div>
    </div>
  );
}

export function Field(props: FieldProps) { return <LabeledControl {...props} />; }
export function Row(props: FieldProps) { return <LabeledControl {...props} horizontal />; }

export function Hint({ tone = "info", children }: { tone?: "info" | "warn"; children: ReactNode }) {
  return <div className={`ecx-hint ecx-hint-${tone}`}>{tone === "warn" ? Icon.warn(15) : Icon.info(15)}<div>{children}</div></div>;
}

// ------------------------------------------------------------------ cài đặt: tải, sửa nháp, lưu

export function useSeoSettings() {
  const query = useSeoQuery<AdminSeoSettings>(`${API}/settings`);
  const { data } = query;
  const [baseline, setBaseline] = useState<AdminSeoSettings | null>(null);
  const [draft, setDraft] = useState<AdminSeoSettings | null>(null);
  const [saving, setSaving] = useState(false);
  const inFlight = useRef(false);
  useEffect(() => {
    if (!data) return;
    setBaseline((current) => current ?? data);
    setDraft((current) => current ?? data);
  }, [data]);

  const changes = baseline && draft ? settingsPatch(baseline, draft) : {};
  const dirty = Object.keys(changes).length > 0;
  const patch = (path: Array<string | number>, value: unknown) => setDraft((current) => {
    if (!current) return current;
    const next = structuredClone(current);
    let parent: any = next;
    for (const key of path.slice(0, -1)) {
      if (!Object.hasOwn(parent, key) || parent[key] == null)
        Object.defineProperty(parent, key, { value: {}, enumerable: true, configurable: true, writable: true });
      parent = parent[key];
    }
    parent[path[path.length - 1]] = value;
    return next;
  });

  async function save() {
    if (!baseline || !draft || !dirty || inFlight.current) return;
    inFlight.current = true;
    setSaving(true);
    function receive(saved: AdminSeoSettings, base: AdminSeoSettings) {
      setBaseline(saved);
      setDraft((current) => current ? rebaseSettings(saved, base, current) : saved);
    }
    try {
      const saved = await api.put<AdminSeoSettings>(`${API}/settings`, { baseVersion: baseline._version, patch: changes });
      receive(saved, draft);
      notify.success(t("ui.seo_settings_saved"));
    } catch (error) {
      if (isConflict(error)) {
        try {
          const latest = await api.get<AdminSeoSettings>(`${API}/settings`);
          receive(latest, baseline);
          notify.error(t("ui.settings_conflict"));
        } catch (reloadError) {
          notify.error((reloadError as Error).message);
        }
      } else notify.error((error as Error).message);
    } finally {
      inFlight.current = false;
      setSaving(false);
    }
  }
  return { settings: draft, query, dirty, saving, patch, save, reset: () => setDraft(baseline) };
}

/** Một mục của khung cài đặt. `group` gom các mục liền nhau dưới một tiêu đề nhỏ ở cột trái. */
export type ShellTab = { value: string; label: string; group?: string };

/**
 * Khung trang cài đặt giống trang Cài đặt của core: danh sách mục ở cột trái, nội dung bên phải.
 * Màn hình hẹp: cột trái thành ô chọn. Thanh lưu dính dưới đáy khi có thay đổi.
 */
export function SettingsShell({ tabs, tab, onTab, dirty, saving, onSave, onReset, children }: {
  tabs: ShellTab[]; tab: string; onTab(v: string): void; dirty: boolean; saving: boolean; onSave(): void; onReset(): void; children: ReactNode;
}) {
  const current = tabs.some((x) => x.value === tab) ? tab : tabs[0]?.value ?? "";
  const savebar = <SeoSaveBar dirty={dirty} saving={saving} onSave={onSave} onReset={onReset} />;
  if (tabs.length < 2) return <div className="ecx-shell"><div className="ecx-shell-body">{children}</div>{savebar}</div>;
  const label = tabs.find((x) => x.value === current)?.label ?? "";
  return (
    <div className="ecx-shell ecx-shell--side">
      <div className="ecx-shell-pick">
        <Select aria-label={t("ui.section")} value={current} onChange={(e) => onTab(e.target.value)}
          options={tabs.map((x) => ({ value: x.value, label: x.group ? `${x.group} › ${x.label}` : x.label }))} />
      </div>
      <nav className="ecx-shell-nav" aria-label={t("ui.section")}>
        {tabs.map((x, i) => (
          <div key={x.value} className="ecx-shell-navitem">
            {x.group && x.group !== tabs[i - 1]?.group && <div className="ecx-shell-group">{x.group}</div>}
            <button type="button" aria-current={x.value === current ? "page" : undefined} onClick={() => onTab(x.value)}
              className={`nav-row nav-row-inline ecx-shell-link${x.value === current ? " is-active" : ""}`}>
              <span>{x.label}</span>
            </button>
          </div>
        ))}
      </nav>
      <div className="ecx-shell-main">
        <h2 className="ecx-shell-title">{label}</h2>
        <div className="ecx-shell-body">{children}</div>
        {savebar}
      </div>
    </div>
  );
}

type SaveBarProps = { dirty: boolean; saving: boolean; onSave(): void; onReset?(): void; canSave?: boolean };

export function SeoSaveBar({ dirty, saving, onSave, onReset, canSave = true }: SaveBarProps) {
  // The SDK exposes the component wrapper even when the host lacks the actual UI.
  const host = (globalThis as typeof globalThis & { __CMS_ADMIN__?: CmsAdmin }).__CMS_ADMIN__;
  if (host?.ui?.StickyActionBar && canSave) {
    // The core bar installs its own unsaved guard.
    return <div className="ecx-core-savebar"><StickyActionBar dirty={dirty} saving={saving} position="bottom"
      onSave={onSave} onDiscard={onReset} changesLabel={t("ui.you_have_unsaved_changes")}
      saveLabel={t("common.save_changes")} discardLabel={t("ui.discard_changes")} /></div>;
  }
  return <FallbackSaveBar dirty={dirty} saving={saving} onSave={onSave} onReset={onReset} canSave={canSave} />;
}

function FallbackSaveBar({ dirty, saving, onSave, onReset, canSave }: SaveBarProps) {
  useUnsavedGuard(dirty);
  if (!dirty || !canSave) return null;
  return <div className="ecx-savebar" role="region" aria-label={t("ui.you_have_unsaved_changes")}>
    <span>{t("ui.you_have_unsaved_changes")}</span>
    {onReset && <Button variant="secondary" disabled={saving} onClick={onReset}>{t("ui.discard_changes")}</Button>}
    <Button variant="primary" loading={saving} onClick={onSave}>{t("common.save_changes")}</Button>
  </div>;
}

export const Loading = () => <div className="ecx-loading" role="status"><Spinner /><span>{t("ui.loading")}</span></div>;

export function LoadError({ error, retry }: { error: unknown; retry(): void }) {
  const message = error instanceof RequestTimeout ? t("ui.load_timeout") : error instanceof Error ? error.message : undefined;
  return <div className="ecx-grid">
    <div role="alert"><Hint tone="warn"><strong>{t("ui.load_failed")}</strong>{message && <div>{message}</div>}</Hint></div>
    <div><Button variant="secondary" onClick={retry}>{t("ui.retry")}</Button></div>
  </div>;
}

/** Chờ dữ liệu: đang tải, hoặc lỗi kèm nút Thử lại (không quay vòng mãi). */
export function Pending({ q }: { q: { error?: unknown; reload(): void } }) {
  return q.error ? <LoadError error={q.error} retry={q.reload} /> : <Loading />;
}

export function QueryNotice({ query, empty }: { query: { loading: boolean; error?: unknown; reload(): void }; empty?: string }) {
  if (query.loading) return <Loading />;
  if (query.error) return <LoadError error={query.error} retry={query.reload} />;
  return <EmptyState title={empty ?? t("ui.no_data")} />;
}

/** Loại nội dung công khai (sản phẩm, loại riêng…) gửi cho bảng điều khiển, audit và sửa hàng loạt; null khi bootstrap chưa tải. */
export function publicTypesParam(postTypes: Array<{ name: string }>, loaded: boolean): string | null {
  return loaded ? encodeURIComponent(postTypes.map((p) => p.name).join(",")) : null;
}

/** Danh sách loại nội dung & phân loại của website (từ bootstrap của admin). */
export function useContentTypes() {
  const query = useSeoQuery<{
    site: { title: string; tagline: string; url: string };
    postTypes: Array<{ name: string; label: string; public: boolean; source?: string }>;
    taxonomies: Array<{ name: string; label: string; public: boolean }>;
  }>("/admin/bootstrap");
  return {
    query, site: query.data?.site,
    postTypes: (query.data?.postTypes ?? []).filter((p) => p.public !== false),
    taxonomies: (query.data?.taxonomies ?? []).filter((item) => item.public !== false),
  };
}

export { Badge, Select };
