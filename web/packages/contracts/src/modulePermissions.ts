import type { DesktopResourceQuerySchema } from "./resourceQuery";

export interface DesktopModulePermissionEntry {
  resource: string;
  action: string;
  resourceFields: string[];
  visibleFields: string[];
  plaintextFields: string[];
  editableFields: string[];
  querySchema: DesktopResourceQuerySchema | null;
}
export interface DesktopModulePermissionSnapshot {
  version: string;
  entries: DesktopModulePermissionEntry[];
}
