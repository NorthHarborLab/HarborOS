import type {
  DesktopSecretManagement,
  DesktopSecretAccess,
  DesktopJsonValue,
  DesktopSecretMaterial,
  DesktopSecretPage,
  DesktopSecretListQuery,
  DesktopSecretListItem,
} from "@desktop/contracts";
import JSONbig from "json-bigint";
import { appAccess, kernelClient, required, unsupported } from "../identityAdministration/kernel";

const losslessJson = JSONbig({ strict: true, storeAsString: true });
function hasUnsafeNumber(value: unknown, lossless: unknown): boolean {
  if (typeof value === "number") return typeof lossless === "string" && String(value) !== lossless;
  if (Array.isArray(value))
    return value.some((entry, index) => hasUnsafeNumber(entry, (lossless as unknown[])[index]));
  if (value && typeof value === "object")
    return Object.entries(value).some(([key, entry]) =>
      hasUnsafeNumber(entry, (lossless as Record<string, unknown>)[key]),
    );
  return false;
}
export function parseSecretResponseJson(text: string): unknown {
  const value: unknown = JSON.parse(text);
  if (hasUnsafeNumber(value, losslessJson.parse(text)))
    throw new Error("密钥响应包含浏览器无法精确保留的数字");
  return value;
}

export const canUseSecretManagement = appAccess((app) => app.secretManagement === true);
const path = "/api/system/secrets";
interface Metadata {
  name: string;
  category: string;
  description: string;
  allowedAppIds: string[];
}
interface Secret extends Metadata {
  id: string;
  secretKey: string;
  createdAtMs: number;
  updatedAtMs: number;
}
interface SecretBridge extends DesktopSecretManagement {
  list(
    query: DesktopSecretListQuery,
  ): Promise<DesktopSecretPage & { items: (DesktopSecretListItem & Secret)[] }>;
  create(
    key: string,
    data: Record<string, DesktopJsonValue>,
    material?: DesktopSecretMaterial & Partial<Metadata>,
    masterPassword?: string,
    scope?: "personal" | "service",
  ): ReturnType<DesktopSecretManagement["create"]>;
  updateMetadata(
    key: string,
    patch: Partial<Metadata>,
  ): ReturnType<DesktopSecretManagement["update"]>;
}
function encode(data: Record<string, DesktopJsonValue>) {
  if (Object.keys(data).length === 1 && typeof data.value === "string") return data.value;
  return JSON.stringify(data);
}
function decode(plaintext: string): Record<string, DesktopJsonValue> {
  if (plaintext.trimStart().startsWith("{")) {
    try {
      const value = parseSecretResponseJson(plaintext);
      if (value && typeof value === "object" && !Array.isArray(value))
        return value as Record<string, DesktopJsonValue>;
    } catch {
      // Arbitrary vault text may look like JSON or contain a lossless integer.
    }
  }
  return { value: plaintext };
}

export function createSecretManagementBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  onChanged(): Promise<void>;
}): SecretBridge {
  const { ensure, send, write } = kernelClient(options, () => options.can("secret.vault/read"));
  // DesktopSecretManagement accepts only positive 32-bit versions. Keep
  // the full timestamp alongside a local revision and recheck before writes.
  let revision = 0;
  const records = new Map<string, Secret & { version: number }>();
  function remember({
    id,
    secretKey,
    name,
    category,
    description,
    allowedAppIds,
    createdAtMs,
    updatedAtMs,
  }: Secret) {
    const old = records.get(secretKey);
    const version = old?.id === id && old.updatedAtMs === updatedAtMs ? old.version : ++revision;
    const row = {
      id,
      secretKey,
      name,
      category,
      description,
      allowedAppIds,
      createdAtMs,
      updatedAtMs,
      version,
    };
    records.set(secretKey, row);
    return row;
  }
  async function load() {
    const { items } = await send<{ items: Secret[] }>(path);
    const keys = new Set(items.map((item) => item.secretKey));
    for (const key of records.keys()) if (!keys.has(key)) records.delete(key);
    return items.map(remember);
  }
  async function find(key: string, expected?: number) {
    if (expected !== undefined || !records.has(key)) await load();
    const row = required(records.get(key));
    if (expected !== undefined && row.version !== expected)
      throw Object.assign(new Error("secret_changed"), { code: "CONFLICT", status: 409 });
    return row;
  }
  const target = (row: Secret) => path + "/" + encodeURIComponent(row.id);
  function saved(row: Secret) {
    const { version } = remember(row);
    return {
      path: row.secretKey,
      version,
      updatedAt: new Date(row.updatedAtMs).toISOString(),
      deleted: false as const,
    };
  }
  const update = (
    key: string,
    plaintext: string | null,
    patch: Partial<Metadata> = {},
    version?: number,
  ) =>
    write(async () => {
      if (plaintext === "") throw new Error("empty_secret");
      const row = await find(key, version ?? records.get(key)?.version);
      const { name, category, description, allowedAppIds } = { ...row, ...patch };
      return saved(
        await send<Secret>(target(row), "PUT", {
          secretKey: row.secretKey,
          name,
          category,
          description,
          plaintext,
          allowedAppIds,
        }),
      );
    });
  let cachedTpmReady: boolean | undefined;
  async function loadTpmReady(): Promise<boolean> {
    if (cachedTpmReady !== undefined) return cachedTpmReady;
    try {
      const status = await send<{ available?: boolean } | undefined>(
        "/api/system/tpm/status",
        "GET",
      );
      cachedTpmReady = status?.available === true;
    } catch {
      cachedTpmReady = false;
    }
    return cachedTpmReady;
  }
  return {
    async access() {
      ensure();
      const tpmReady = await loadTpmReady();
      return {
        mfaRequired: false,
        tpmReady,
        activeProtectionMode: (tpmReady
          ? "tpm2"
          : "software") as DesktopSecretAccess["activeProtectionMode"],
        hasUsbKey: false,
        hasMasterPassword: !tpmReady,
        canUseUsbKey: false,
        canSetPassword: true,
      };
    },
    async list(query) {
      const term = query.search?.toLowerCase();
      const tpmReady = await loadTpmReady();
      const rows = (await load()).filter(
        (row) =>
          query.view !== "folders" &&
          row.secretKey.startsWith(query.prefix ?? "") &&
          (!term ||
            [row.secretKey, row.name, row.category, row.description].some((value) =>
              value.toLowerCase().includes(term),
            )),
      );
      const items = rows.slice(query.offset, query.offset + query.limit).map((row) => ({
        ...row,
        allowedAppIds: [...row.allowedAppIds],
        path: row.secretKey,
        isDirectory: false,
        protectionMode: (tpmReady ? "tpm2" : "host-key") as "tpm2" | "host-key",
        kind: row.category,
        updatedAt: new Date(row.updatedAtMs).toISOString(),
      }));
      return { ...query, items, total: rows.length };
    },
    async reveal(key) {
      const row = await find(key);
      const result = await send<{ id: string; secretKey: string; plaintext: string }>(
        target(row) + "/reveal",
        "POST",
      );
      if (result.id !== row.id || result.secretKey !== key) throw new Error("invalid_secret");
      return { path: key, version: row.version, data: decode(result.plaintext) };
    },
    create: (secretKey, data, material) =>
      write(async () => {
        if (material?.generate || material?.kind === "folder") return unsupported();
        return saved(
          await send<Secret>(path, "POST", {
            secretKey,
            name: material?.name ?? secretKey,
            category: material?.category ?? material?.kind ?? "custom",
            description: material?.description ?? "",
            plaintext: encode(data),
            allowedAppIds: material?.allowedAppIds ?? [],
          }),
        );
      }),
    update: (key, version, data) => update(key, encode(data), {}, version),
    updateMetadata: (key, patch) => update(key, null, patch),
    remove: (key, version) =>
      write(async () => {
        const row = await find(key, version);
        await send<void>(target(row), "DELETE");
        records.delete(key);
        return {
          path: key,
          version,
          deleted: true as const,
          currentVersion: version,
          currentVersionDeleted: true,
        };
      }),
    async detectUsbKey() {
      ensure();
      return {
        available: false,
        provider: "file",
        extensionInstalled: false,
        fileSystemAccessSupported: false,
        unlocked: false,
      };
    },
    renameFolder: unsupported,
    deleteFolder: unsupported,
    exportRecovery: unsupported,
    restoreRecovery: unsupported,
    initAndBindUsbKey: unsupported,
    unlockUsbKey: unsupported,
    lockUsbKey: unsupported,
    unbindUsbKey: unsupported,
    upgradeProtection: unsupported,
    getSshSettings: unsupported,
    updateSshSettings: unsupported,
    startSsh: unsupported,
    checkSsh: unsupported,
    issueSsh: unsupported,
    certificates: unsupported,
    revokeSsh: unsupported,
  };
}
