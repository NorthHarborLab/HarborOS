import type {
  DesktopNotificationAdminKind,
  DesktopNotificationChannelTestInput,
  DesktopNotificationChannelTestResult,
  DesktopNotificationChannelUpdate,
  DesktopNotificationLevel,
  DesktopNotificationLevelPolicy,
  DesktopNotificationTargetAccountOption,
  DesktopNotificationsAdmin,
} from "@desktop/contracts";
import type { AppManifest } from "@desktop/core";
import { appAccess, kernelClient } from "../identityAdministration/kernel";
import { parseSecretRecordReferences } from "./secretKeyReferences";

const access = appAccess((app) => app.notificationManagement === "channels");
export function canUseNotificationsAdmin(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  kind: DesktopNotificationAdminKind,
  permission: string,
): boolean {
  return kind === "channels" && access(running, installed, permissions, permission);
}
const path = "/api/system/notifications/channels";
const target = (id: string) => path + "/" + encodeURIComponent(id);
interface ChannelInput {
  code?: string | null;
  name: string;
  kind: "webhook" | "telegram" | "smtp" | "email";
  endpointOrTarget: string;
  secretKeyRef: string | null;
  minSeverity: DesktopNotificationLevel;
  enabled: boolean;
  settingsJson?: string | null;
}
interface Channel extends ChannelInput {
  id: string;
  updatedAtMs: number;
}
interface NotificationInput {
  title: string;
  body: string;
  severity: DesktopNotificationLevel;
}
interface ChannelBridge extends DesktopNotificationsAdmin {
  createChannel(input: ChannelInput): Promise<Channel>;
  deleteChannel(id: string): Promise<void>;
  updateChannel(
    id: string,
    input: DesktopNotificationChannelUpdate | ChannelInput,
  ): ReturnType<DesktopNotificationsAdmin["updateChannel"]>;
  testChannel(
    id: string,
    input: DesktopNotificationChannelTestInput | NotificationInput,
  ): Promise<DesktopNotificationChannelTestResult>;
}

function adapterOf(kind: string): "email" | "telegram" | "webhook" {
  if (kind === "smtp" || kind === "email") return "email";
  if (kind === "telegram") return "telegram";
  return "webhook";
}

function channelInput(
  input: ChannelInput | DesktopNotificationChannelUpdate,
  fallbackId?: string,
  fallbackKind?: Channel["kind"],
): ChannelInput {
  if ("settingsJson" in input && !("kind" in input)) {
    const parsed = JSON.parse(input.settingsJson) as Partial<ChannelInput> & {
      host?: string;
      fromAddress?: string;
      timeoutSeconds?: number;
    };
    const kind = parsed.kind ?? fallbackKind ?? "webhook";
    const normalizedKind = kind === "smtp" ? "email" : kind;
    return {
      code: fallbackId ?? normalizedKind,
      kind: normalizedKind,
      endpointOrTarget: parsed.endpointOrTarget ?? parsed.host ?? "",
      minSeverity: parsed.minSeverity ?? "info",
      name: input.name,
      enabled: input.isEnabled,
      secretKeyRef: input.secretReference,
      settingsJson: input.settingsJson,
    };
  }
  const { code, kind, endpointOrTarget, minSeverity, name, enabled, secretKeyRef, settingsJson } =
    input as ChannelInput;
  return {
    ...(code !== undefined ? { code } : {}),
    kind,
    endpointOrTarget,
    minSeverity,
    name,
    enabled,
    secretKeyRef,
    ...(settingsJson !== undefined ? { settingsJson } : {}),
  };
}

export function createNotificationsAdminBridge(options: {
  active(): boolean;
  can(permission: string): boolean;
  kind: DesktopNotificationAdminKind;
  onChanged(): Promise<void>;
  signal: AbortSignal;
}): ChannelBridge {
  const { ensure, send, write } = kernelClient(
    options,
    () => options.kind === "channels" && options.can("notification.channel/read"),
  );
  const kinds = new Map<string, Channel["kind"]>();
  return {
    async channels() {
      const { items } = await send<{ items: Channel[] }>(path);
      kinds.clear();
      return items.map(
        ({
          id,
          code,
          name,
          kind,
          endpointOrTarget,
          minSeverity,
          enabled,
          secretKeyRef,
          settingsJson,
          updatedAtMs,
        }) => {
          const channelKey = code || id;
          kinds.set(channelKey, kind);
          kinds.set(id, kind);
          const resolvedSettings =
            settingsJson && settingsJson.trim().length > 0 && settingsJson.trim() !== "{}"
              ? settingsJson
              : JSON.stringify(
                  kind === "webhook"
                    ? { kind, endpointOrTarget, minSeverity }
                    : kind === "telegram"
                      ? { timeoutSeconds: 10 }
                      : { kind, endpointOrTarget, minSeverity },
                );
          return {
            id: channelKey,
            name,
            adapterCode: adapterOf(kind),
            hasSecret: !!secretKeyRef,
            isAvailable: true,
            isEnabled: enabled,
            secretReference: secretKeyRef,
            settingsJson: resolvedSettings,
            updatedAt: new Date(updatedAtMs).toISOString(),
            version: String(updatedAtMs),
          };
        },
      );
    },
    async channelEditAccess(id) {
      ensure();
      return { id, editableFields: ["name", "isEnabled", "settings", "secretReference"] };
    },
    async channelSecretReferences() {
      const { items } = await send<{ items: { secretKey: string }[] }>("/api/system/secrets");
      const keys = items.map((item) => item.secretKey);
      const validPaths = keys.filter(
        (key) =>
          /^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u.test(
            key,
          ) && !key.split("/").some((segment) => segment === "." || segment === ".."),
      );
      if (validPaths.length > 0 && validPaths.length === keys.length) {
        return parseSecretRecordReferences(validPaths);
      }
      return keys;
    },
    createChannel: (input) =>
      write(async () => {
        const row = await send<Channel>(path, "POST", channelInput(input));
        const key = row.code || row.id;
        kinds.set(key, row.kind);
        kinds.set(row.id, row.kind);
        return row;
      }),
    updateChannel: (id, input) =>
      write(async () => {
        const row = await send<Channel>(
          target(id),
          "PUT",
          channelInput(input, id, kinds.get(id)),
        );
        const key = row.code || row.id;
        kinds.set(key, row.kind);
        kinds.set(row.id, row.kind);
        return {
          code: key,
          updatedAt: new Date(row.updatedAtMs).toISOString(),
          version: String(row.updatedAtMs),
        };
      }),
    deleteChannel: (id) =>
      write(async () => {
        await send<void>(target(id), "DELETE");
        kinds.delete(id);
      }),
    async testChannel(code, input) {
      ensure();
      if ("dryRun" in input) {
        return send<DesktopNotificationChannelTestResult>(
          `${target(code)}/test`,
          "POST",
          { target: input.target, dryRun: input.dryRun },
        );
      }
      const { title, body, severity } = input;
      await send("/api/system/notifications/test", "POST", { title, body, severity });
      return {
        code,
        adapterCode: adapterOf(kinds.get(code) ?? code),
        dryRun: false,
        succeeded: true,
      };
    },
    async levelPolicies() {
      const rows = await send<
        Array<{
          level: DesktopNotificationLevel;
          name: string;
          isEnabled: boolean;
          targetAccountIds: string[];
          updatedAtMs: number;
        }>
      >("/api/system/notifications/level-policies");
      return rows.map((row): DesktopNotificationLevelPolicy => ({
        level: row.level,
        name: row.name,
        isEnabled: row.isEnabled,
        targetAccountIds: row.targetAccountIds,
        version: String(row.updatedAtMs),
        updatedAt: new Date(row.updatedAtMs).toISOString(),
      }));
    },
    async recipientOptions() {
      return send<DesktopNotificationTargetAccountOption[]>(
        "/api/system/notifications/recipients",
      );
    },
    updateLevelPolicy: (level, input) =>
      write(async () => {
        const updated = await send<{
          level: DesktopNotificationLevel;
          name: string;
          isEnabled: boolean;
          targetAccountIds: string[];
          updatedAtMs: number;
        }>(
          `/api/system/notifications/level-policies/${encodeURIComponent(level)}`,
          "PUT",
          { isEnabled: input.isEnabled, targetAccountIds: input.targetAccountIds },
        );
        return {
          level: updated.level,
          version: String(updated.updatedAtMs),
          updatedAt: new Date(updated.updatedAtMs).toISOString(),
        };
      }),
  };
}
