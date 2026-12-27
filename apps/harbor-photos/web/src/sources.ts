import type { DesktopAppBackend, DesktopDialogs } from "@harbor/desktop-sdk";

export interface Source {
  id: string;
  root: string;
  expires: number;
  completed: number;
  failures: number;
  preview: boolean;
  media: boolean;
  count: number;
}

export async function load(backend: DesktopAppBackend): Promise<Source[]> {
  const response = await backend.request({ path: "/sources", method: "GET" });
  if (response.status !== 200) throw new Error("sources_unavailable");
  return JSON.parse(response.bodyText) as Source[];
}

export function choose(dialogs: DesktopDialogs) {
  return dialogs.selectDirectory({ backgroundIndex: true });
}
