export interface DesktopSudoStatus {
  allowSudo: boolean;
  isSuperAdmin: boolean;
  elevated: boolean;
  elevatedUntil: string | null;
  remainingSeconds: number;
  requireMfa: boolean;
  hostAgentConnected: boolean;
}

export interface DesktopSudo {
  status(): Promise<DesktopSudoStatus>;
  requestElevation(reason?: string): Promise<DesktopSudoStatus>;
  revoke(): Promise<DesktopSudoStatus>;
}

export type DesktopSudoMethod = `sudo.${keyof DesktopSudo}`;
