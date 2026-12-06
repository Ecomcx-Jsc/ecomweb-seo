import type { SeoSettings } from "../../frontend/lib/settings";

export type AdminSeoSettings = SeoSettings & {
  _version: string;
  _redirectStatusCodes: Record<number, number>;
};

type SettingsPatch = Record<string, unknown>;

const isObject = (value: unknown): value is SettingsPatch =>
  value !== null && typeof value === "object" && !Array.isArray(value);

function diff(before: SettingsPatch, after: SettingsPatch): SettingsPatch {
  const patch: Array<[string, unknown]> = [];
  for (const key of new Set([...Object.keys(before), ...Object.keys(after)])) {
    const a = before[key];
    const b = after[key];
    if (isObject(b)) {
      const changed = diff(isObject(a) ? a : {}, b);
      if (Object.keys(changed).length || !isObject(a)) patch.push([key, changed]);
    } else if (JSON.stringify(a) !== JSON.stringify(b)) {
      patch.push([key, b ?? null]);
    }
  }
  return Object.fromEntries(patch);
}

export function settingsPatch(before: AdminSeoSettings, after: AdminSeoSettings): SettingsPatch {
  const patch = diff({ ...before }, { ...after });
  delete patch._version;
  delete patch._redirectStatusCodes;
  return patch;
}

function apply(base: SettingsPatch, patch: SettingsPatch): SettingsPatch {
  const next = { ...base };
  for (const [key, value] of Object.entries(patch)) {
    const previous = Object.hasOwn(base, key) ? base[key] : undefined;
    Object.defineProperty(next, key, { value: isObject(value) ? apply(isObject(previous) ? previous : {}, value) : value,
      enumerable: true, configurable: true, writable: true });
  }
  return next;
}

export function rebaseSettings(saved: AdminSeoSettings, submitted: AdminSeoSettings, draft: AdminSeoSettings): AdminSeoSettings {
  return { ...saved, ...apply({ ...saved }, settingsPatch(submitted, draft)) };
}

export function isConflict(error: unknown): boolean {
  return (error as { status?: number } | null)?.status === 409;
}
