import type {
  DesktopSecretManagement,
  DesktopSecretAccess,
  DesktopJsonValue,
  DesktopSecretMaterial,
  DesktopSecretPage,
  DesktopSecretListQuery,
  DesktopSecretListItem,
  DesktopSecretScope,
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
const foldersPath = "/api/system/secrets/folders";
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
  scope?: DesktopSecretScope;
  version?: number;
  expiresAtMs?: number | null;
}
interface SecretBridge extends DesktopSecretManagement {
  list(
    query: DesktopSecretListQuery,
  ): Promise<DesktopSecretPage & { items: (DesktopSecretListItem & Partial<Secret>)[] }>;
  create(
    key: string,
    data: Record<string, DesktopJsonValue>,
    material?: DesktopSecretMaterial & Partial<Metadata>,
    masterPassword?: string,
    scope?: DesktopSecretScope,
  ): ReturnType<DesktopSecretManagement["create"]>;
  updateMetadata(
    key: string,
    patch: Partial<Metadata>,
    scope?: DesktopSecretScope,
  ): ReturnType<DesktopSecretManagement["update"]>;
}
function normalizeScope(scope?: DesktopSecretScope): DesktopSecretScope {
  return scope === "personal" ? "personal" : "service";
}
function scopeQueryUrl(base: string, scope?: DesktopSecretScope): string {
  return scope === "personal" ? `${base}?scope=personal` : base;
}
function cleanFolderPath(raw?: string): string {
  return (raw ?? "").trim().replace(/^\/+|\/+$/g, "");
}
function collectFolderPaths(explicitFolders: readonly string[], rows: readonly Secret[]): string[] {
  const all = new Set<string>();
  const addAncestors = (rawPath: string, includeLeaf: boolean) => {
    const clean = cleanFolderPath(rawPath);
    if (!clean) return;
    const segments = clean.split("/").filter(Boolean);
    const limit = includeLeaf ? segments.length : segments.length - 1;
    let current = "";
    for (let index = 0; index < limit; index += 1) {
      current = current ? `${current}/${segments[index]!}` : segments[index]!;
      all.add(current);
    }
  };
  for (const folder of explicitFolders) addAncestors(folder, true);
  for (const row of rows) addAncestors(row.secretKey, false);
  return [...all].sort((left, right) => left.localeCompare(right));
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
  let revision = 0;
  const recordsByScope = new Map<
    DesktopSecretScope,
    Map<string, Secret & { version: number; scope: DesktopSecretScope }>
  >([
    ["service", new Map()],
    ["personal", new Map()],
  ]);
  function scopeMap(scope?: DesktopSecretScope) {
    const normalized = normalizeScope(scope);
    let map = recordsByScope.get(normalized);
    if (!map) {
      map = new Map();
      recordsByScope.set(normalized, map);
    }
    return map;
  }
  function remember(secret: Secret, requestedScope?: DesktopSecretScope) {
    const normalizedScope = normalizeScope(secret.scope ?? requestedScope);
    const map = scopeMap(normalizedScope);
    const old = map.get(secret.secretKey);
    const version =
      old?.id === secret.id && old.updatedAtMs === secret.updatedAtMs
        ? old.version
        : typeof secret.version === "number" && secret.version > 0
          ? secret.version
          : ++revision;
    const row = {
      id: secret.id,
      secretKey: secret.secretKey,
      name: secret.name,
      category: secret.category,
      description: secret.description,
      allowedAppIds: [...secret.allowedAppIds],
      createdAtMs: secret.createdAtMs,
      updatedAtMs: secret.updatedAtMs,
      expiresAtMs: secret.expiresAtMs ?? null,
      scope: normalizedScope,
      version,
    };
    map.set(secret.secretKey, row);
    return row;
  }
  async function load(requestedScope?: DesktopSecretScope) {
    const normalizedScope = normalizeScope(requestedScope);
    const map = scopeMap(normalizedScope);
    const response = await send<{ items: Secret[]; folders?: string[] }>(
      scopeQueryUrl(path, normalizedScope),
    );
    const items = response.items ?? [];
    const keys = new Set(items.map((item) => item.secretKey));
    for (const key of map.keys()) {
      if (!keys.has(key)) map.delete(key);
    }
    return {
      items: items.map((item) => remember(item, normalizedScope)),
      folders: response.folders ?? [],
    };
  }
  async function find(key: string, expected?: number, requestedScope?: DesktopSecretScope) {
    const normalizedScope = normalizeScope(requestedScope);
    const map = scopeMap(normalizedScope);
    if (expected !== undefined || !map.has(key)) await load(normalizedScope);
    const row = required(map.get(key));
    if (expected !== undefined && row.version !== expected) {
      throw Object.assign(new Error("secret_changed"), { code: "CONFLICT", status: 409 });
    }
    return row;
  }
  const target = (row: Secret) => path + "/" + encodeURIComponent(row.id);
  function saved(row: Secret, requestedScope?: DesktopSecretScope) {
    const { version } = remember(row, requestedScope);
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
    requestedScope?: DesktopSecretScope,
  ) =>
    write(async () => {
      if (plaintext === "") throw new Error("empty_secret");
      const normalizedScope = normalizeScope(requestedScope);
      const row = await find(key, version ?? scopeMap(normalizedScope).get(key)?.version, normalizedScope);
      const { name, category, description, allowedAppIds } = { ...row, ...patch };
      return saved(
        await send<Secret>(target(row), "PUT", {
          secretKey: row.secretKey,
          name,
          category,
          description,
          plaintext,
          allowedAppIds,
          ...(normalizedScope === "personal" ? { scope: "personal" } : {}),
        }),
        normalizedScope,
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
    async access(scope) {
      ensure();
      const tpmReady = await loadTpmReady();
      const isService = normalizeScope(scope) === "service";
      return {
        mfaRequired: false,
        tpmReady,
        activeProtectionMode: (tpmReady
          ? "tpm2"
          : isService
            ? "host-key"
            : "software") as DesktopSecretAccess["activeProtectionMode"],
        hasUsbKey: false,
        hasMasterPassword: !tpmReady && !isService,
        canUseUsbKey: false,
        canSetPassword: !isService,
      };
    },
    async list(query) {
      const normalizedScope = normalizeScope(query.scope);
      const term = query.search?.trim().toLowerCase() ?? "";
      const cleanPrefix = cleanFolderPath(query.prefix);
      const dirPrefix = cleanPrefix ? `${cleanPrefix}/` : "";
      const tpmReady = await loadTpmReady();
      const loaded = await load(normalizedScope);

      if (query.view === "folders") {
        const folderPaths = collectFolderPaths(loaded.folders, loaded.items).filter(
          (folderPath) =>
            (!dirPrefix || folderPath.startsWith(dirPrefix)) &&
            (!term || folderPath.toLowerCase().includes(term)),
        );
        const items: (DesktopSecretListItem & Partial<Secret>)[] = folderPaths
          .slice(query.offset, query.offset + query.limit)
          .map((folderPath) => ({
            path: folderPath,
            name: folderPath.split("/").at(-1) ?? folderPath,
            isDirectory: true,
            protectionMode: "none",
            kind: "folder",
            deleted: false,
          }));
        return { ...query, scope: normalizedScope, items, total: folderPaths.length };
      }

      const rows = loaded.items.filter((row) => {
        if (dirPrefix && !row.secretKey.startsWith(dirPrefix)) return false;
        const rest = dirPrefix ? row.secretKey.slice(dirPrefix.length) : row.secretKey;
        if (!rest) return false;
        if (cleanPrefix && !term && rest.includes("/")) return false;
        if (
          term &&
          ![row.secretKey, row.name, row.category, row.description].some((value) =>
            value.toLowerCase().includes(term),
          )
        ) {
          return false;
        }
        return true;
      });
      const items = rows.slice(query.offset, query.offset + query.limit).map((row) => {
        const rest = dirPrefix ? row.secretKey.slice(dirPrefix.length) : row.secretKey;
        return {
          ...row,
          allowedAppIds: [...row.allowedAppIds],
          path: row.secretKey,
          name: rest || row.name,
          isDirectory: false,
          protectionMode: (tpmReady ? "tpm2" : "host-key") as "tpm2" | "host-key",
          kind: row.category,
          expiresAt:
            typeof row.expiresAtMs === "number"
              ? new Date(row.expiresAtMs).toISOString()
              : undefined,
          updatedAt: new Date(row.updatedAtMs).toISOString(),
        };
      });
      return { ...query, scope: normalizedScope, items, total: rows.length };
    },
    async reveal(key, _mfaCode, _masterPassword, scope) {
      const normalizedScope = normalizeScope(scope);
      const row = await find(key, undefined, normalizedScope);
      const result = await send<{ id: string; secretKey: string; plaintext: string }>(
        target(row) + "/reveal",
        "POST",
      );
      if (result.id !== row.id || result.secretKey !== key) throw new Error("invalid_secret");
      return { path: key, version: row.version, data: decode(result.plaintext) };
    },
    create: (secretKey, data, material, _masterPassword, scope) =>
      write(async () => {
        const normalizedScope = normalizeScope(scope);
        const cleanKey = cleanFolderPath(secretKey);
        if (material?.kind === "folder") {
          await send<{ affectedCount: number }>(foldersPath, "POST", {
            path: cleanKey,
            ...(normalizedScope === "personal" ? { scope: "personal" } : {}),
          });
          return {
            path: cleanKey,
            version: 1,
            updatedAt: new Date().toISOString(),
            deleted: false as const,
          };
        }
        const shouldGenerate = material?.generate === true;
        const expiresAtMs = material?.expiresAt ? Date.parse(material.expiresAt) : undefined;
        const payload: Record<string, unknown> = {
          secretKey: cleanKey,
          name: material?.name ?? cleanKey.split("/").at(-1) ?? cleanKey,
          category: material?.category ?? material?.kind ?? "custom",
          description: material?.description ?? "",
          plaintext: shouldGenerate ? null : encode(data),
          allowedAppIds: material?.allowedAppIds ?? [],
          ...(normalizedScope === "personal" ? { scope: "personal" } : {}),
          ...(shouldGenerate ? { generate: true } : {}),
          ...(material?.hosts ? { hosts: material.hosts } : {}),
          ...(material?.days !== undefined ? { days: material.days } : {}),
          ...(expiresAtMs !== undefined && Number.isFinite(expiresAtMs) ? { expiresAtMs } : {}),
        };
        return saved(await send<Secret>(path, "POST", payload), normalizedScope);
      }),
    update: (key, version, data, _mfaCode, _masterPassword, scope) =>
      update(key, encode(data), {}, version, scope),
    updateMetadata: (key, patch, scope) => update(key, null, patch, undefined, scope),
    remove: (key, version, _masterPassword, scope) =>
      write(async () => {
        const normalizedScope = normalizeScope(scope);
        const row = await find(key, version, normalizedScope);
        await send<void>(target(row), "DELETE");
        scopeMap(normalizedScope).delete(key);
        return {
          path: key,
          version,
          deleted: true as const,
          currentVersion: version,
          currentVersionDeleted: true,
        };
      }),
    renameFolder: (input) =>
      write(async () => {
        const normalizedScope = normalizeScope(input.scope);
        const result = await send<{ affectedCount: number }>(foldersPath, "PUT", {
          path: cleanFolderPath(input.path),
          name: input.name.trim(),
          ...(normalizedScope === "personal" ? { scope: "personal" } : {}),
        });
        scopeMap(normalizedScope).clear();
        return result.affectedCount;
      }),
    deleteFolder: (input) =>
      write(async () => {
        const normalizedScope = normalizeScope(input.scope);
        const params = new URLSearchParams({ path: cleanFolderPath(input.path) });
        if (normalizedScope === "personal") params.set("scope", "personal");
        const result = await send<{ affectedCount: number }>(
          `${foldersPath}?${params.toString()}`,
          "DELETE",
        );
        scopeMap(normalizedScope).clear();
        return result.affectedCount;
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
