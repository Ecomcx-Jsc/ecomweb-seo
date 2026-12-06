import { useEffect, useState } from "react";
import { api } from "@ecomcx/ecomweb-admin-sdk";

export const READ_TIMEOUT_MS = 20_000;

export class RequestTimeout extends Error {
  constructor() {
    super("The request timed out.");
    this.name = "RequestTimeout";
  }
}

export async function withDeadline<T>(request: Promise<T>, ms = READ_TIMEOUT_MS): Promise<T> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  try {
    return await Promise.race([request, new Promise<never>((_, reject) => {
      timer = setTimeout(() => reject(new RequestTimeout()), ms);
    })]);
  } finally {
    clearTimeout(timer);
  }
}

type Result<T> = { data?: T; error?: unknown };

export type SeoQuery<T> = { data?: T; error?: unknown; loading: boolean; reload(): void };

export function useSeoQuery<T>(path: string | null): SeoQuery<T> {
  const [attempt, setAttempt] = useState(0);
  const [settled, setSettled] = useState<{ path: string; attempt: number; result: Result<T> }>();
  useEffect(() => {
    if (path === null) return;
    let current = true;
    const complete = (result: Result<T>) => {
      if (current) setSettled({ path, attempt, result });
    };
    void withDeadline(Promise.resolve().then(() => api.get<T>(path))).then(
      (data) => complete({ data }),
      (error: unknown) => complete({ error }),
    );
    return () => { current = false; };
  }, [path, attempt]);

  const fresh = settled?.path === path && settled.attempt === attempt ? settled.result : undefined;
  // Keep the last data of the same path while it reloads, so lists do not flash a spinner.
  const stale = !fresh && settled?.path === path && settled.result.data !== undefined ? { data: settled.result.data } : undefined;
  const result: Result<T> = fresh ?? stale ?? {};
  return { data: result.data, error: result.error, loading: path !== null && !fresh, reload: () => setAttempt((n) => n + 1) };
}
