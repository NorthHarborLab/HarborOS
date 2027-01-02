import type {
  createDesktopClient,
  DesktopCreatePortPreviewTicketInput,
  DesktopHostPortExposure,
  DesktopHostPortExposureFilter,
  DesktopHostPortIpFamily,
  DesktopHostPortItem,
  DesktopHostPortProtocol,
  DesktopHostPortProtocolFilter,
  DesktopHostPortsList,
  DesktopHostPortsQuery,
  DesktopHostPortsSummary,
  DesktopHostPortTerminateProcessInput,
  DesktopHostPortTerminateProcessResult,
  DesktopPortPreviewTicket,
  DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";

export type HostPortsDesktopClient = ReturnType<typeof createDesktopClient>;

export type {
  DesktopCreatePortPreviewTicketInput,
  DesktopHostPortExposure,
  DesktopHostPortExposureFilter,
  DesktopHostPortIpFamily,
  DesktopHostPortItem,
  DesktopHostPortProtocol,
  DesktopHostPortProtocolFilter,
  DesktopHostPortsList,
  DesktopHostPortsQuery,
  DesktopHostPortsSummary,
  DesktopHostPortTerminateProcessInput,
  DesktopHostPortTerminateProcessResult,
  DesktopPortPreviewTicket,
  DesktopSudoStatus,
};

export type PreviewViewportPreset = "responsive" | "desktop" | "tablet" | "mobile";

export type AutoRefreshIntervalSec = 0 | 5 | 15;

export type SemanticTone = "accent" | "success" | "warning" | "danger" | "info" | "neutral";

export type TerminateSignalKind = "SIGTERM" | "SIGKILL";

export interface PortFilterState {
  search: string;
  protocol: DesktopHostPortProtocolFilter;
  exposure: DesktopHostPortExposureFilter;
  pid: number | null;
}

export interface ViewportPresetOption {
  key: PreviewViewportPreset;
  label: string;
  shortLabel: string;
  widthPx: number | null;
}

export interface PreviewSessionState {
  port: number;
  targetPath: string;
  bootstrapUrl: string;
  previewOrigin: string;
  expiresAt: string;
  issuedAtMs: number;
}

export type HostPortsResolvedIntent =
  | {
      kind: "focus-port";
      port?: number;
      pid?: number;
    }
  | {
      kind: "preview-port";
      port: number;
      path: string;
    };

export type QuickPortParseResult =
  | {
      ok: true;
      port: number;
      path: string;
    }
  | {
      ok: false;
      reason: string;
    };

export type PreviewPathValidationResult =
  | {
      ok: true;
      path: string;
    }
  | {
      ok: false;
      reason: string;
    };
