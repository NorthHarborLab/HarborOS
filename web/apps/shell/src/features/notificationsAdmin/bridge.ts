import type {
  DesktopNotificationAdminKind,
  DesktopNotificationChannelUpdate,
  DesktopNotificationsAdmin,
  DesktopNotificationLevel,
  DesktopNotificationChannelTestInput,
  DesktopNotificationChannelTestResult,
} from "@desktop/contracts";
import type { AppManifest } from "@desktop/core";
import { appAccess, kernelClient, unsupported } from "../identityAdministration/kernel";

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
  name: string;
  kind: "webhook" | "telegram" | "smtp";
  endpointOrTarget: string;
  secretKeyRef: string | null;
  minSeverity: DesktopNotificationLevel;
  enabled: boolean;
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
function channelInput(
  input: ChannelInput | DesktopNotificationChannelUpdate,
  fallbackKind?: Channel["kind"],
): ChannelInput {
  if ("settingsJson" in input) {
    const parsed = JSON.parse(input.settingsJson) as Partial<ChannelInput> & { host?: string };
    return {
      kind: parsed.kind ?? fallbackKind ?? "webhook",
      endpointOrTarget: parsed.endpointOrTarget ?? parsed.host ?? "",
      minSeverity: parsed.minSeverity ?? "info",
      name: input.name,
      enabled: input.isEnabled,
      secretKeyRef: input.secretReference,
    };
  }
  const { kind, endpointOrTarget, minSeverity, name, enabled, secretKeyRef } = input;
  return { kind, endpointOrTarget, minSeverity, name, enabled, secretKeyRef };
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
  const kinds = new Map<string, string>();
  return {
    async channels() {
      const { items } = await send<{ items: Channel[] }>(path);
      kinds.clear();
      return items.map(
        ({ id, name, kind, endpointOrTarget, minSeverity, enabled, secretKeyRef, updatedAtMs }) => {
          kinds.set(id, kind);
          return {
            id,
            name,
            adapterCode: kind,
            hasSecret: !!secretKeyRef,
            isAvailable: true,
            isEnabled: enabled,
            secretReference: secretKeyRef,
            settingsJson: JSON.stringify({ kind, endpointOrTarget, minSeverity }),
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
      return items.map((item) => item.secretKey);
    },
    createChannel: (input) =>
      write(async () => {
        const row = await send<Channel>(path, "POST", channelInput(input));
        kinds.set(row.id, row.kind);
        return row;
      }),
    updateChannel: (id, input) =>
      write(async () => {
        const row = await send<Channel>(
          target(id),
          "PUT",
          channelInput(input, kinds.get(id) as Channel["kind"] | undefined),
        );
        kinds.set(row.id, row.kind);
        return {
          code: row.id,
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
      // TestNotification always delivers to eligible webhooks. Never send a dry run.
      if ("dryRun" in input && input.dryRun) return unsupported();
      // A legacy target may contain a private address. Do not broadcast it.
      const { title, body, severity } =
        "title" in input ? input : { title: "HarborOS", body: "", severity: "info" };
      await send("/api/system/notifications/test", "POST", { title, body, severity });
      return { code, adapterCode: kinds.get(code) ?? code, dryRun: false, succeeded: true };
    },
    async levelPolicies() {
      ensure();
      return [];
    },
    async recipientOptions() {
      ensure();
      return [];
    },
    updateLevelPolicy: unsupported,
  };
}
