import { request } from "../auth/api";

export interface BudgetPolicy {
  scopeKey: string;
  dailyLimitUsd: string;
  maxOutputTokens: number;
  maxConcurrency: number;
  updatedAtMs: number;
}

export type BudgetScope = "global" | "app" | "account" | "task";

export function scopeKey(scope: BudgetScope, app: string, id: string): string {
  if (scope === "global") return "global";
  if (scope === "account") {
    return /^[1-9][0-9]{0,18}$/.test(id) && BigInt(id) <= 9223372036854775807n
      ? "account:" + id
      : "";
  }
  if (!/^[a-z][a-z0-9-]{1,47}$/.test(app)) return "";
  if (scope === "app") return "app:" + app;
  const key = "task:" + app + ":" + id;
  return /^[A-Za-z0-9_.:-]{1,100}$/.test(id) && key.length <= 120 ? key : "";
}

// Keep money and Snowflake IDs as strings across the browser/kernel boundary.
export function validLimit(usd: string): boolean {
  return (
    /^(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/.test(usd) &&
    usd.replace(".", "").replace(/^0/, "").length <= 28
  );
}

const path = "/api/system/ai/budgets";

export function readBudgets(signal: AbortSignal) {
  return request<BudgetPolicy[]>(path, { signal });
}

export function saveBudget(policy: BudgetPolicy, signal: AbortSignal) {
  return request<void>(path, {
    method: "PUT",
    headers: policy.updatedAtMs ? {} : { "If-None-Match": "*" },
    body: JSON.stringify(policy),
    signal,
  });
}

export function removeBudget(policy: BudgetPolicy, signal: AbortSignal) {
  const params = new URLSearchParams({
    scopeKey: policy.scopeKey,
    updatedAtMs: String(policy.updatedAtMs),
  });
  return request<void>(path + "?" + params, { method: "DELETE", signal });
}
