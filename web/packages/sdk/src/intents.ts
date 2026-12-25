import {
  encodeAppIntent,
  parseAppIntent,
  type DesktopAppIntent,
  type DesktopAppIntentKind,
  type DesktopDebugHttpEndpointIntent,
  type DesktopFocusPortIntent,
  type DesktopOpenLocalCwdIntent,
  type DesktopOpenParams,
  type DesktopOpenProjectPathIntent,
  type DesktopOpenRemoteFilesIntent,
  type DesktopOpenRemoteHostIntent,
  type DesktopOpenSqliteFileIntent,
  type DesktopOpenWorkspaceIntent,
  type DesktopPrefillFirewallPortIntent,
  type DesktopPreviewPortIntent,
  type DesktopRevealPathIntent,
} from "@desktop/contracts";

export {
  encodeAppIntent,
  parseAppIntent,
  type DesktopAppIntent,
  type DesktopAppIntentKind,
  type DesktopDebugHttpEndpointIntent,
  type DesktopFocusPortIntent,
  type DesktopOpenLocalCwdIntent,
  type DesktopOpenProjectPathIntent,
  type DesktopOpenRemoteFilesIntent,
  type DesktopOpenRemoteHostIntent,
  type DesktopOpenSqliteFileIntent,
  type DesktopOpenWorkspaceIntent,
  type DesktopPrefillFirewallPortIntent,
  type DesktopPreviewPortIntent,
  type DesktopRevealPathIntent,
};

export interface DesktopIntentWindowClient {
  window: {
    open(appId: string, params?: DesktopOpenParams): Promise<void>;
  };
}

export function openAppIntent(
  client: DesktopIntentWindowClient,
  appId: string,
  intent: DesktopAppIntent,
): Promise<void> {
  return client.window.open(appId, encodeAppIntent(intent));
}
