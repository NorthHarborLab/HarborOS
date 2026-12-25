import { request } from "../auth/api";
import type {
  DesktopStorageItem,
  DesktopStorageMutateResponse,
  DesktopStorageMutation,
  DesktopStorageSnapshot,
} from "./types";

function parseSnapshot(value: unknown): DesktopStorageSnapshot {
  if (!value || typeof value !== "object") throw new Error("桌面应用数据快照无效");
  const data = value as Record<string, unknown>;
  if (!Array.isArray(data.entries)) {
    throw new Error("桌面应用数据快照格式无效");
  }
  const entries: DesktopStorageItem[] = [];
  let maxUpdatedMs = 0;
  for (const item of data.entries) {
    if (!item || typeof item !== "object") continue;
    const row = item as Record<string, unknown>;
    if (
      typeof row.appId !== "string" ||
      typeof row.key !== "string" ||
      !row.appId ||
      !row.key ||
      typeof row.revision !== "number" ||
      !Number.isSafeInteger(row.revision) ||
      row.revision < 1
    ) {
      continue;
    }
    let parsedValue: unknown = row.value;
    if (parsedValue === undefined && typeof row.valueJson === "string") {
      try {
        parsedValue = JSON.parse(row.valueJson) as unknown;
      } catch {
        continue;
      }
    }
    if (typeof row.updatedAtMs === "number" && row.updatedAtMs > maxUpdatedMs) {
      maxUpdatedMs = row.updatedAtMs;
    }
    entries.push({
      appId: row.appId,
      key: row.key,
      value: parsedValue as DesktopStorageItem["value"],
      revision: row.revision,
      expiresAt: typeof row.expiresAt === "number" ? row.expiresAt : null,
    });
  }
  return {
    entries,
    updatedAt: maxUpdatedMs > 0 ? new Date(maxUpdatedMs).toISOString() : null,
  };
}

function parseMutateResponse(value: unknown): DesktopStorageMutateResponse {
  if (!value || typeof value !== "object") throw new Error("桌面应用数据保存响应无效");
  const data = value as Record<string, unknown>;
  const applied = typeof data.applied === "number" ? data.applied : 0;
  const updatedAt =
    typeof data.updatedAt === "string"
      ? data.updatedAt
      : typeof data.updatedAtMs === "number"
        ? new Date(data.updatedAtMs).toISOString()
        : new Date().toISOString();
  return { applied, updatedAt };
}

export function createDesktopStorageApi(_environment: () => string) {
  void _environment;
  return {
    fetchSnapshot: () =>
      request("/api/desktop/storage", undefined, (text) =>
        parseSnapshot(JSON.parse(text) as unknown),
      ),
    mutate: (operations: DesktopStorageMutation[]) => {
      const mutations: Array<{ appId: string; key: string; valueJson: string | null }> = [];
      const clearAppIds: string[] = [];
      let clearAccount = false;
      for (const op of operations) {
        if (op.type === "clearAccount") {
          clearAccount = true;
        } else if (op.type === "clearApp") {
          clearAppIds.push(op.appId);
        } else if (op.type === "remove") {
          mutations.push({ appId: op.appId, key: op.key, valueJson: null });
        } else if (op.type === "set") {
          mutations.push({
            appId: op.appId,
            key: op.key,
            valueJson: JSON.stringify(op.value),
          });
        }
      }
      return request(
        "/api/desktop/storage/mutate",
        {
          method: "POST",
          body: JSON.stringify({
            mutations,
            ...(clearAppIds.length ? { clearAppIds } : {}),
            ...(clearAccount ? { clearAccount: true } : {}),
          }),
        },
        (text) => parseMutateResponse(JSON.parse(text) as unknown),
      );
    },
  };
}
