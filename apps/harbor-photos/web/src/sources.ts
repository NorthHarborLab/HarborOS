import type { DesktopAppBackend, DesktopDialogs } from "@mistyberry/desktop-sdk";

export interface Source {
  id: string;
  root: string;
  expires: number;
  completed: number;
  failures: number;
  preview: boolean;
  media: boolean;
  derive?: boolean;
  largeVideo?: boolean;
  count: number;
}

export async function load(backend: DesktopAppBackend): Promise<Source[]> {
  const response = await backend.request({ path: "/sources", method: "GET" });
  if (response.status !== 200) throw new Error("sources_unavailable");
  return JSON.parse(response.bodyText) as Source[];
}

export const originalLimit = 128 * 1024 * 1024;

export function mediaAccess(
  source: Pick<Source, "preview" | "media" | "largeVideo"> | undefined,
  path: string,
  size: number,
) {
  if (!source) return "missing";
  if (size > originalLimit && !(source.largeVideo && /\.(mp4|m4v|webm|mov|mkv|avi)$/i.test(path)))
    return "oversize";
  if (source.media && source.preview) return "original";
  if (source.preview && size <= 4 * 1024 * 1024 && /\.(png|jpe?g|webp)$/i.test(path))
    return "preview";
  return "restricted";
}

export function choose(dialogs: DesktopDialogs, initialPath?: string) {
  return dialogs.selectDirectory({
    backgroundIndex: true,
    ...(initialPath ? { initialPath } : {}),
  });
}
