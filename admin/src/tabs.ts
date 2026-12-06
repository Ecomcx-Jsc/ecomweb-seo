import { useEffect, useState } from "react";
import { useAdminRoute } from "@ecomcx/ecomweb-admin-sdk";

export function readTab(search: string, hash: string) {
  return new URLSearchParams(search).get("tab") ??
    (hash.startsWith("#/") ? new URLSearchParams(hash.split("?")[1] ?? "").get("tab") : null);
}

export function tabDestination(path: string, search: string, hash: string, tab: string) {
  const query = new URLSearchParams(search);
  query.set("tab", tab);
  return path + "?" + query + (hash.startsWith("#/") ? "" : hash);
}

export function useHashTab(fallback: string, tabs?: ReadonlyArray<{ value: string }>): [string, (item: string) => void] {
  const route = useAdminRoute();
  const [hash, setHash] = useState(() => window.location.hash);
  useEffect(() => {
    const sync = () => setHash(window.location.hash);
    window.addEventListener("popstate", sync);
    window.addEventListener("hashchange", sync);
    return () => {
      window.removeEventListener("popstate", sync);
      window.removeEventListener("hashchange", sync);
    };
  }, []);
  const requested = route.query.tab ?? readTab("", hash);
  const current = requested && (!tabs || tabs.some((item) => item.value === requested)) ? requested : fallback;
  return [current, (item) => {
    if (item === current || (tabs && !tabs.some((tab) => tab.value === item))) return;
    // The SDK router uses pushState and keeps its history entries in sync.
    route.navigate(tabDestination(route.path, window.location.search, window.location.hash, item));
  }];
}
