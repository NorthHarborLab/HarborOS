import type { DesktopSudo, DesktopSudoMethod } from "@desktop/contracts";

function invalid(message = "Sudo 提权请求参数无效"): Error {
  return Object.assign(new Error(message), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

export async function dispatchSudo(
  method: DesktopSudoMethod,
  raw: unknown,
  capability?: DesktopSudo,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未提供 Sudo 提权能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "sudo.status":
      exact(params, []);
      return capability.status();
    case "sudo.requestElevation": {
      exact(params, ["reason"]);
      if (params.reason === undefined) return capability.requestElevation();
      if (typeof params.reason !== "string" || params.reason.length > 500) throw invalid();
      const reason = params.reason.trim();
      return reason ? capability.requestElevation(reason) : capability.requestElevation();
    }
    case "sudo.revoke":
      exact(params, []);
      return capability.revoke();
    default:
      throw invalid();
  }
}
