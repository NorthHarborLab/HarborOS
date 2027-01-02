import type {
  DesktopAppCommandDefinition,
  DesktopAppIntentDefinition,
  DesktopFileHandlerDefinition,
  DesktopWidgetDefinition,
} from "@desktop/contracts";
export interface Size {
  width: number;
  height: number;
}
export interface Bounds extends Size {
  x: number;
  y: number;
}
export interface AppNavigationCategory {
  key: string;
  name: string;
  icon?: string;
  iconBackground?: string;
  sort: number;
}
export interface AppNavigation {
  visible: boolean;
  menuKey?: string;
  name?: string;
  icon?: string;
  iconBackground?: string;
  sort: number;
  categories: AppNavigationCategory[];
}
export interface AppManifest {
  id: string;
  packageName?: string;
  menuId?: string;
  navigation?: AppNavigation;
  name: string;
  description: string;
  icon: string;
  iconUrl?: string;
  packageIcon?: string;
  iconBackground?: string;
  version: string;
  entryUrl: string;
  protocolVersion: number;
  permissions: string[];
  permissionMode?: "all" | "any";
  optionalPermissions?: string[];
  notificationScope?: "module" | "inbox";
  selfService?: boolean;
  systemStatus?: boolean;
  hostServices?: boolean;
  hostPackages?: boolean;
  hostFirewall?: boolean;
  hostLadder?: boolean;
  hostTerminal?: boolean;
  hostDocker?: boolean;
  widgets?: DesktopWidgetDefinition[];
  fileHandlers?: DesktopFileHandlerDefinition[];
  intents?: DesktopAppIntentDefinition[];
  commands?: DesktopAppCommandDefinition[];
  mbpkgBackend?: boolean;
  hostMonitor?: boolean;
  hostPorts?: boolean;
  hostGateway?: boolean;
  hostLogs?: boolean;
  hostBackup?: boolean;
  hostDisks?: boolean;
  devWorkbench?: boolean;
  devEditor?: boolean;
  devDatabase?: boolean;
  devApiClient?: boolean;
  hostSftp?: boolean;
  personalProfile?: "read" | "edit";
  userManagement?: boolean;
  permissionManagement?: boolean;
  secretManagement?: boolean;
  scheduledTaskManagement?: boolean;
  auditManagement?: "person";
  identityAdministration?: "security";
  notificationManagement?: "channels";
  foundationManagement?: "permissions";
  aiManagement?: "settings" | "playground" | "invocations" | "jobs";
  storageManagement?: "local-files" | "object-storage";
  bucketStorage?: "app-dir" | "full";
  defaultSize: Size;
  minSize: Size;
}
export const snapSides = [
  "left",
  "right",
  "top-left",
  "top-right",
  "bottom-left",
  "bottom-right",
] as const;
export type SnapSide = (typeof snapSides)[number];
export interface DesktopWindow {
  id: string;
  app: AppManifest;
  title: string;
  bounds: Bounds;
  restoreBounds: Bounds;
  /** Owned by this iframe connection and excluded from saved layouts. */
  headerless?: boolean;
  compactBounds?: Bounds;
  minimized: boolean;
  maximized: boolean;
  snapped?: SnapSide;
  dirty: boolean;
  alwaysOnTop: boolean;
  settingsEnabled?: boolean;
  settingsActive?: boolean;
  settingsLabel?: string;
  zIndex: number;
  status: "loading" | "ready" | "failed";
  error: string;
}
export interface DesktopPreferences {
  themeMode: "light" | "dark" | "system";
  accentColor: string;
  wallpaperId: string;
  backgroundColor: string;
  shortcutAppIds: string[];
  timeZone: string;
  version: number;
}
export interface DesktopConfig {
  environment: string;
  catalogUrl: string;
  allowedAppOrigins: string[];
}
