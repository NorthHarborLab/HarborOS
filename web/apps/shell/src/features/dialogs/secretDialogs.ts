import { shallowRef } from "vue";
import type { DesktopPickedSecret, DesktopSecretPickerOptions } from "@desktop/contracts";
import { request } from "../auth/api";

export type SecretScope = "service" | "personal";

export interface SecretSummaryRow {
  id: string;
  secretKey: string;
  name: string;
  category: string;
  description: string;
  allowedAppIds: string[];
  updatedAtMs: number;
  scope?: SecretScope;
}

export interface SecretDialogSession {
  appId: string;
  appName: string;
  options: DesktopSecretPickerOptions;
  list(): Promise<SecretSummaryRow[]>;
  selectExisting(row: SecretSummaryRow): Promise<void>;
  createAndGrant(input: {
    secretKey: string;
    name: string;
    category: string;
    description: string;
    plaintext: string;
    scope?: SecretScope;
  }): Promise<void>;
  cancel(): void;
}

function formatPickedSecretKey(secretKey: string, scope?: SecretScope): string {
  const clean = secretKey.trim();
  if (scope === "personal") {
    return clean.startsWith("personal:") ? clean : `personal:${clean}`;
  }
  return clean;
}

export function createSecretDialogs() {
  const active = shallowRef<SecretDialogSession>();

  function bind(appId: string, appName: string, signal: AbortSignal, check: () => void) {
    return (options: DesktopSecretPickerOptions = {}): Promise<DesktopPickedSecret | null> => {
      check();
      if (active.value) {
        throw Object.assign(new Error("dialog_busy"), { code: "BUSY" });
      }
      const controller = new AbortController();
      const sessionSignal = controller.signal;
      return new Promise<DesktopPickedSecret | null>((resolve) => {
        const finish = (result: DesktopPickedSecret | null) => {
          if (active.value !== dialog) return;
          clearTimeout(timer);
          signal.removeEventListener("abort", cancel);
          controller.abort();
          active.value = undefined;
          resolve(result);
        };
        const cancel = () => finish(null);
        const dialog: SecretDialogSession = {
          appId,
          appName,
          options,
          cancel,
          async list() {
            check();
            const res = await request<{ items: SecretSummaryRow[] }>(
              "/api/system/secrets?scope=all",
              {
                method: "GET",
                signal: sessionSignal,
              },
            );
            return (res.items ?? []).map((item) => ({
              ...item,
              scope: item.scope === "personal" ? "personal" : "service",
            }));
          },
          async selectExisting(row) {
            check();
            if (!row.allowedAppIds.includes(appId) && !row.allowedAppIds.includes("*")) {
              await request(`/api/system/secrets/${encodeURIComponent(row.id)}/grant-app`, {
                method: "POST",
                signal: sessionSignal,
                body: JSON.stringify({ appId }),
              });
            }
            check();
            finish({
              secretKey: formatPickedSecretKey(row.secretKey, row.scope),
              name: row.name,
              category: row.category,
            });
          },
          async createAndGrant(input) {
            check();
            const targetScope: SecretScope = input.scope === "personal" ? "personal" : "service";
            const created = await request<SecretSummaryRow>("/api/system/secrets", {
              method: "POST",
              signal: sessionSignal,
              body: JSON.stringify({
                secretKey: input.secretKey.trim(),
                name: input.name.trim(),
                category: input.category.trim() || "app",
                description: input.description.trim(),
                plaintext: input.plaintext,
                allowedAppIds: [appId],
                ...(targetScope === "personal" ? { scope: "personal" } : {}),
              }),
            });
            check();
            const effectiveScope: SecretScope =
              created.scope === "personal" || targetScope === "personal" ? "personal" : "service";
            finish({
              secretKey: formatPickedSecretKey(created.secretKey, effectiveScope),
              name: created.name,
              category: created.category,
            });
          },
        };
        const timer = setTimeout(cancel, 300_000);
        signal.addEventListener("abort", cancel, { once: true });
        active.value = dialog;
      });
    };
  }

  return { active, bind };
}
