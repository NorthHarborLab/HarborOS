import type { DesktopAiSettings } from "@mistyberry/desktop-sdk";

export function settingsAfterRefresh(
  next: DesktopAiSettings,
  currentEditableFields: readonly string[],
): { snapshot: DesktopAiSettings; editableFields: string[] } {
  return {
    snapshot: { ...next, editableFields: [] },
    editableFields: [...currentEditableFields],
  };
}

export function editableFieldsAfterAccess(
  permitted: boolean,
  accessFields: readonly string[] | undefined,
): string[] {
  return permitted && accessFields ? [...accessFields] : [];
}
