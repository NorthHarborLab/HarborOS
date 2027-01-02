import type {
  DesktopJsonValue,
  DesktopSecretListItem,
  DesktopSecretMaterial,
} from "@mistyberry/desktop-sdk";
export type VaultSection = "personal" | "service" | "ssh" | "protection";
export type SecretRow = DesktopSecretListItem;
export type SecretData = Record<string, DesktopJsonValue>;
export interface SecretDraft {
  material?: DesktopSecretMaterial;
  path: string;
  json: string;
  version?: number;
}
export type ProtectedAction = "reveal" | "update";
