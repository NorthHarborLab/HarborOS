import type { DesktopModulePermissionSnapshot } from "@desktop/contracts";
export interface DesktopFrameworkPermissions {
  snapshot(): DesktopModulePermissionSnapshot | undefined;
  subscribe(listener: (snapshot: DesktopModulePermissionSnapshot) => void): () => void;
}
let current: DesktopFrameworkPermissions | undefined;
export function bindDesktopFrameworkPermissions(value: DesktopFrameworkPermissions) {
  current = value;
  return () => {
    if (current === value) current = undefined;
  };
}
export function desktopFrameworkPermissions() {
  return current;
}
