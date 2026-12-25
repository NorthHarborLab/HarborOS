import type { DesktopContext } from "@desktop/contracts";
export interface DesktopBootstrap extends Pick<
  DesktopContext,
  "instanceId" | "sessionId" | "generation"
> {
  hostOrigin: string;
}
export function readDesktopBootstrap(fragment = location.hash): DesktopBootstrap {
  const params = new URLSearchParams(fragment.replace(/^#/, ""));
  const encoded = params.get("desktop");
  if (!encoded) throw new Error("Missing desktop bootstrap");
  try {
    const value = JSON.parse(
      decodeURIComponent(escape(atob(encoded.replace(/-/g, "+").replace(/_/g, "/")))),
    ) as DesktopBootstrap;
    if (
      new URL(value.hostOrigin).origin !== value.hostOrigin ||
      !value.instanceId ||
      !value.sessionId ||
      !Number.isSafeInteger(value.generation)
    )
      throw new Error();
    return value;
  } catch {
    throw new Error("Invalid desktop bootstrap");
  }
}
export function encodeDesktopBootstrap(value: DesktopBootstrap): string {
  return btoa(unescape(encodeURIComponent(JSON.stringify(value))))
    .replace(/=/g, "")
    .replace(/\+/g, "-")
    .replace(/\//g, "_");
}
