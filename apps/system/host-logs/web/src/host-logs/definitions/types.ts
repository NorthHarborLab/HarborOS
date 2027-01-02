import type { DesktopHostLogQuery } from "@mistyberry/desktop-sdk";

export type LogFilters = Required<Omit<DesktopHostLogQuery, "limit">>;
export type View = "journal" | "tools";
export type InstallTarget = "host-packages" | "host-terminal";
