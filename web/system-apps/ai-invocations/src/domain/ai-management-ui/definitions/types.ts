import type {
  DesktopAiCliQuotasResponse,
  DesktopAiInvocation,
  DesktopAiModelUsageSummary,
  DesktopAiUsageOverview,
  DesktopAiUsageSummary,
} from "@mistyberry/desktop-sdk";
import type { LocalDateRange } from "./dateRange";

export type InvocationView = "cli" | "records" | "usage";
export type ModelSummaryRow = DesktopAiModelUsageSummary & { rowKey: string };

export interface InvocationFilters extends LocalDateRange {
  model: string;
  scene: string;
  status: string;
}

export interface InvocationManagementState {
  canReadUsage: boolean;
  cliQuotas?: DesktopAiCliQuotasResponse;
  cliQuotasError: string;
  error: string;
  loadingCliQuotas: boolean;
  loadingOverview: boolean;
  loadingRecords: boolean;
  loadingUsage: boolean;
  overview?: DesktopAiUsageOverview;
  overviewError: string;
  readableFields?: string[];
  ready: boolean;
  selected?: DesktopAiInvocation;
  usage?: DesktopAiUsageSummary;
  widgetAdded: boolean;
}

export interface InvocationTokenCostRow {
  cost: string;
  key: string;
  label: string;
  rate: string;
  tokens: string;
  total: boolean;
}
