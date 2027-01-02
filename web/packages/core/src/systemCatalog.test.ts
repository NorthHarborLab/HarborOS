import { existsSync, readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import { canOpenApp, parseCatalog } from "./catalog";
import type { DesktopConfig } from "./types";

interface RawPackageManifest {
  id: string;
  name: string;
  description: string;
  version: string;
  icon: string;
  webEntry: string;
  defaultSize: { width: number; height: number };
  minSize: { width: number; height: number };
  capabilities: string[];
  backend?: { entrypoint: string } | null;
  widgets?: unknown[];
  fileHandlers?: unknown[];
  intents?: unknown[];
  commands?: unknown[];
  services?: unknown[];
  locales?: Record<string, { name: string; description: string }>;
}

const config: DesktopConfig = {
  environment: "mistyberry-os",
  catalogUrl: "http://10.99.0.5:81/api/desktop/catalog",
  allowedAppOrigins: ["http://10.99.0.5:82", "http://10.99.0.5:83"],
};

function nav(key: string, name: string, icon: string, categorySort: number, appSort: number) {
  return { visible: true, sort: appSort, categories: [{ key, name, icon, sort: categorySort }] };
}

function toKernelCatalogItem(manifest: RawPackageManifest, isSystem: boolean) {
  const hasBackend = manifest.backend != null;
  const legacyShellCaps = isSystem ? manifest.capabilities.filter((cap) => cap.includes("/")) : [];
  const base: Record<string, unknown> = {
    id: manifest.id,
    name: manifest.locales?.["zh-CN"]?.name ?? manifest.name,
    kind: isSystem ? "system" : "package",
    category: "apps",
    icon: manifest.icon,
    defaultSize: manifest.defaultSize,
    minSize: manifest.minSize,
    alwaysAllowed: manifest.id === "notification-center",
    entryUrl: `http://10.99.0.5:82/packages/${manifest.id}/${manifest.version}/${manifest.webEntry}`,
    description: manifest.locales?.["zh-CN"]?.description ?? manifest.description,
    widgets: (manifest.widgets ?? []).map((w) => {
      const widget = w as {
        defaultSize: { columns: number; rows: number };
        minSize?: { columns: number; rows: number };
        maxSize?: { columns: number; rows: number };
      };
      return {
        ...widget,
        minSize: widget.minSize ?? widget.defaultSize,
        maxSize: widget.maxSize ?? { columns: 6, rows: 4 },
      };
    }),
    fileHandlers: manifest.fileHandlers ?? [],
    showOnDesktopByDefault: true,
    version: manifest.version,
    protocolVersion: 1,
    permissions: legacyShellCaps.length > 0 ? [legacyShellCaps[0]] : [],
    optionalPermissions: legacyShellCaps.length > 1 ? legacyShellCaps.slice(1) : [],
    navigation: nav("packages", "已安装软件", "Package", 90, 100),
    ...(isSystem ? (hasBackend ? { mbpkgBackend: true } : {}) : { mbpkgBackend: hasBackend }),
    ...(manifest.intents?.length ? { intents: manifest.intents } : {}),
    ...(manifest.commands?.length ? { commands: manifest.commands } : {}),
    ...(manifest.services?.length ? { services: manifest.services } : {}),
  };

  if (!isSystem) return base;

  const presentation: Record<string, Record<string, unknown>> = {
    "mistyberry-store": {
      category: "system",
      showOnDesktopByDefault: false,
      navigation: {
        visible: false,
        sort: 20,
        categories: [{ key: "system", name: "系统与安全", icon: "ShieldCheck", sort: 10 }],
      },
    },
    "notification-center": {
      category: "utilities",
      showOnDesktopByDefault: false,
      navigation: nav("system", "系统与安全", "ShieldCheck", 10, 30),
      notificationScope: "inbox",
    },
    "user-management": {
      category: "security",
      navigation: nav("system", "系统与安全", "ShieldCheck", 10, 40),
      userManagement: true,
    },
    "secret-management": {
      category: "security",
      navigation: nav("system", "系统与安全", "ShieldCheck", 10, 50),
      secretManagement: true,
    },
    "system-audit": {
      category: "security",
      permissionMode: "any",
      navigation: nav("system", "系统与安全", "ShieldCheck", 10, 60),
      auditManagement: "person",
    },
    "task-management": {
      category: "security",
      navigation: nav("system", "系统与安全", "ShieldCheck", 10, 70),
      scheduledTaskManagement: true,
    },
    "notification-channels": {
      category: "security",
      navigation: nav("system", "系统与安全", "ShieldCheck", 10, 80),
      notificationManagement: "channels",
    },
    "ai-settings": {
      category: "ai",
      navigation: nav("ai", "AI 服务", "Sparkles", 20, 10),
      aiManagement: "settings",
    },
    "ai-playground": {
      category: "ai",
      navigation: nav("ai", "AI 服务", "Sparkles", 20, 20),
      aiManagement: "playground",
    },
    "ai-invocations": {
      category: "ai",
      navigation: nav("ai", "AI 服务", "Sparkles", 20, 30),
      aiManagement: "invocations",
    },
    "local-files": {
      category: "storage",
      navigation: nav("storage", "文件存储", "FolderOpen", 30, 10),
    },
    "object-storage": {
      category: "storage",
      navigation: nav("storage", "文件存储", "FolderOpen", 30, 20),
    },
    "host-monitor": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 10),
      hostMonitor: true,
    },
    "host-disks": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 20),
      hostDisks: true,
    },
    "host-services": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 30),
      hostServices: true,
    },
    "host-packages": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 40),
      hostPackages: true,
    },
    "host-logs": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 50),
      hostLogs: true,
    },
    "host-terminal": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 60),
    },
    "host-firewall": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 70),
      hostFirewall: true,
    },
    "host-ports": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 80),
      hostPorts: true,
    },
    "host-network": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 85),
    },
    "host-gateway": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 90),
    },
    "host-backup": {
      category: "host",
      navigation: nav("host", "主机与系统", "Server", 40, 100),
    },
  };

  return { ...base, ...(presentation[manifest.id] ?? {}) };
}

describe("seeded system .mbpkg manifests", () => {
  it("parses every system package in the policy plus mistyberry-ladder", () => {
    const repoRoot = resolve(__dirname, "../../../..");
    const systemRoot = resolve(repoRoot, "apps/system");
    const systemEntries = readdirSync(systemRoot)
      .sort()
      .map((dir) => resolve(systemRoot, dir, "manifest.json"))
      .filter((file) => existsSync(file))
      .map((file) => JSON.parse(readFileSync(file, "utf8")) as RawPackageManifest);

    const policy = JSON.parse(
      readFileSync(resolve(repoRoot, "scripts/verify/system-package-policy.json"), "utf8"),
    );
    const systemIds = Object.keys(policy).sort();
    expect(systemEntries.map((entry) => entry.id).sort()).toEqual(systemIds);

    const ladderManifest = JSON.parse(
      readFileSync(resolve(repoRoot, "apps/mistyberry-ladder/manifest.json"), "utf8"),
    ) as RawPackageManifest;

    const payload = {
      items: [
        ...systemEntries.map((manifest) => toKernelCatalogItem(manifest, true)),
        toKernelCatalogItem(ladderManifest, false),
      ],
    };

    const parsed = parseCatalog(payload, config, "http://10.99.0.5:81");
    expect(parsed.map((app) => app.id).sort()).toEqual([...systemIds, "mistyberry-ladder"].sort());

    const synthesizedPermissions = new Set<string>();
    for (const app of parsed) {
      for (const perm of [...app.permissions, ...(app.optionalPermissions ?? [])]) {
        if (perm.includes("/")) synthesizedPermissions.add(perm);
      }
    }
    const permList = [...synthesizedPermissions];

    for (const app of parsed) {
      expect(canOpenApp(app, permList)).toBe(true);
    }

    for (const id of [
      "local-files",
      "object-storage",
      "host-terminal",
      "host-network",
      "host-gateway",
      "host-backup",
    ]) {
      const app = parsed.find((entry) => entry.id === id);
      expect(app?.mbpkgBackend).toBe(true);
      expect(app?.permissions).toEqual([]);
    }

    const ai = parsed.find((entry) => entry.id === "ai-settings");
    expect(ai?.mbpkgBackend).toBe(true);
    expect(ai?.permissions).toEqual(["ai.settings/read"]);
    expect(ai?.optionalPermissions).toEqual(["ai.settings/edit", "ai.model/read"]);

    const store = parsed.find((entry) => entry.id === "mistyberry-store");
    expect(store?.navigation?.visible).toBe(false);
  });
});
