import type { DesktopAiModel, DesktopAiProvider } from "@mistyberry/desktop-sdk";

export type SettingsSection = "models" | "providers";
export type SettingsRow = DesktopAiModel | DesktopAiProvider;

export interface EditorState {
  defaultProviderCode?: string;
  originalIdentity?: string;
  row?: SettingsRow;
  section: SettingsSection;
}

export interface DeletingState {
  row: SettingsRow;
  section: SettingsSection;
}
