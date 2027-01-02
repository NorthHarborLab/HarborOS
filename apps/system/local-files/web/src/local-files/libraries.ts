import type { DesktopAppBackend } from "@mistyberry/desktop-sdk";

export interface Library {
  key: string;
  name: string;
}

export const libraryLocation = (key: string) => "library:" + key;

export async function discoverLibraries(backend: DesktopAppBackend): Promise<Library[]> {
  const response = await backend.request({ method: "GET", path: "/libraries" });
  if (response.status !== 200) throw new Error("library_discovery_failed");
  return JSON.parse(response.bodyText) as Library[];
}
