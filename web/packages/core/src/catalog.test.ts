import { expect, it } from "vitest";
import { canOpenApp, parseCatalog } from "./catalog";

it("validates unified audit center entry permissions under all and any modes", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const entry = {
    id: "system-audit",
    name: "系统审计",
    description: "人员审计、系统操作审计与审计配置",
    icon: "ClipboardCheck",
    version: "1.0.0",
    entryUrl: "https://modules.example/audit/",
    protocolVersion: 1,
    defaultSize: { width: 1080, height: 700 },
    minSize: { width: 760, height: 500 },
  };
  const parse = (permissions: string[], capability = "person", permissionMode?: string) =>
    parseCatalog(
      {
        apps: [
          {
            ...entry,
            auditManagement: capability,
            permissions,
            ...(permissionMode ? { permissionMode } : {}),
          },
        ],
      },
      config,
      "https://desktop.example",
    );
  expect(parse(["audit.event/read"])[0]?.auditManagement).toBe("person");
  expect(() => parse(["audit.system/read"])).toThrow(/读取权限/);
  expect(() => parse(["audit.event/read"], "system")).toThrow(/清单/);

  const [combined] = parse(
    ["audit.event/read", "audit.system/read", "audit.settings/read"],
    "person",
    "any",
  );
  expect(canOpenApp(combined!, ["audit.event/read"])).toBe(true);
  expect(canOpenApp(combined!, ["audit.system/read"])).toBe(true);
  expect(canOpenApp(combined!, ["audit.settings/read"])).toBe(true);
  expect(canOpenApp(combined!, ["desktop.package/read"])).toBe(false);
  expect(() => parse(["audit.event/read", "identity.person/read"], "person", "any")).toThrow(
    /组合入口/,
  );
});

it("limits identity administration to security", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const entry = {
    id: "identity-administration",
    name: "身份治理",
    description: "身份治理",
    icon: "ShieldCheck",
    version: "1.0.0",
    entryUrl: "https://modules.example/identity-administration/",
    protocolVersion: 1,
    defaultSize: { width: 1080, height: 700 },
    minSize: { width: 760, height: 500 },
  };
  const parse = (identityAdministration: string, permission: string) =>
    parseCatalog(
      { apps: [{ ...entry, identityAdministration, permissions: [permission] }] },
      config,
      "https://desktop.example",
    );
  expect(parse("security", "identity.security/read")[0]?.identityAdministration).toBe("security");
  expect(() => parse("security", "identity.device/read")).toThrow(/读取权限/);
  for (const [kind, permission] of [
    ["sessions", "identity.session/read"],
    ["devices", "identity.device/read"],
    ["accounts", "identity.person/read"],
  ] as const)
    expect(() => parse(kind, permission)).toThrow(/清单/);
});

it("allows optional security read only for the combined MistyBerry Info status entry", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const entry = {
    id: "mistyberry-info",
    name: "MistyBerry Info",
    description: "服务状态与安全策略",
    icon: "mistyberry:mistyberry-info",
    version: "1.0.0",
    entryUrl: "https://modules.example/mistyberry-info/",
    protocolVersion: 1,
    defaultSize: { width: 1060, height: 680 },
    minSize: { width: 720, height: 500 },
    systemStatus: true,
    identityAdministration: "security",
    permissions: [],
    optionalPermissions: ["identity.security/read", "identity.security/edit"],
  };
  const parse = (changes: Partial<typeof entry> = {}) =>
    parseCatalog({ apps: [{ ...entry, ...changes }] }, config, "https://desktop.example");
  const [app] = parse();
  expect(app).toMatchObject(entry);
  expect(canOpenApp(app!, [])).toBe(true);
  expect(() => parse({ id: "other-app" })).toThrow(/读取权限/);
  expect(() => parse({ systemStatus: false })).toThrow(/读取权限/);
  expect(() => parse({ optionalPermissions: ["identity.security/edit"] })).toThrow(/读取权限/);
  expect(() =>
    parse({ identityAdministration: "sessions", optionalPermissions: ["identity.session/read"] }),
  ).toThrow(/清单/);
});

it("validates unified notification config entry permissions under all and any modes", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const entry = {
    id: "notification-channels",
    name: "通知配置",
    description: "通知渠道与投递策略",
    icon: "Bell",
    version: "1.0.0",
    entryUrl: "https://modules.example/notification-management/",
    protocolVersion: 1,
    defaultSize: { width: 1080, height: 700 },
    minSize: { width: 760, height: 500 },
  };
  const parse = (permissions: string[], capability = "channels", permissionMode?: string) =>
    parseCatalog(
      {
        apps: [
          {
            ...entry,
            notificationManagement: capability,
            permissions,
            ...(permissionMode ? { permissionMode } : {}),
          },
        ],
      },
      config,
      "https://desktop.example",
    );
  expect(parse(["notification.channel/read"])[0]?.notificationManagement).toBe("channels");
  expect(() => parse(["notification.business/read"])).toThrow(/读取权限/);
  expect(() => parse(["notification.channel/read"], "businesses")).toThrow(/清单/);
  expect(() => parse(["notification.channel/read"], "deliveries")).toThrow(/清单/);

  expect(() =>
    parse(["notification.channel/read", "notification.business/read"], "channels", "any"),
  ).toThrow(/组合入口/);
  expect(() =>
    parse(["notification.channel/read", "notification.delivery/read"], "channels", "any"),
  ).toThrow(/组合入口/);
});

it("keeps storage management packages isolated by their trusted kind", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const entry = {
    id: "storage",
    name: "存储",
    description: "存储管理",
    icon: "Folder",
    version: "1.0.0",
    entryUrl: "https://modules.example/storage/",
    protocolVersion: 1,
    defaultSize: { width: 1080, height: 700 },
    minSize: { width: 760, height: 500 },
  };
  for (const [kind, resource, other] of [
    ["local-files", "storage.local-file", "storage.bucket"],
    ["object-storage", "storage.bucket", "storage.local-file"],
  ] as const) {
    const parse = (permissions: string[], capability: string = kind) =>
      parseCatalog(
        { apps: [{ ...entry, storageManagement: capability, permissions }] },
        config,
        "https://desktop.example",
      );
    expect(parse([`${resource}/read`])[0]?.storageManagement).toBe(kind);
    expect(() => parse([`${other}/read`, `${resource}/edit`])).toThrow(/读取权限/);
    expect(() => parse([`${resource}/read`], "files")).toThrow(/清单/);
    expect(() => parse([`${resource}/read`], "buckets")).toThrow(/清单/);
    expect(() => parse([`${resource}/read`], "providers")).toThrow(/清单/);
  }
  const combined = parseCatalog(
    {
      apps: [
        {
          ...entry,
          id: "object-storage",
          storageManagement: "object-storage",
          permissionMode: "any",
          permissions: ["storage.bucket/read", "storage.provider/read"],
        },
      ],
    },
    config,
    "https://desktop.example",
  );
  expect(combined[0]?.storageManagement).toBe("object-storage");
  const withBucketStorage = parseCatalog(
    {
      apps: [
        {
          ...entry,
          id: "notes",
          bucketStorage: "app-dir",
          permissions: ["storage.file/read"],
        },
      ],
    },
    config,
    "https://desktop.example",
  );
  expect(withBucketStorage[0]?.bucketStorage).toBe("app-dir");
});

it("allows remote files packages to declare hostSftp together with local-files storage", () => {
  const [app] = parseCatalog(
    {
      apps: [
        {
          id: "remote-files",
          name: "远程文件",
          description: "本机与远程主机双栏文件管理",
          icon: "FolderSync",
          version: "1.0.0",
          entryUrl: "https://modules.example/remote-files/",
          protocolVersion: 1,
          hostSftp: true,
          storageManagement: "local-files",
          permissions: ["host.sftp/read", "storage.local-file/read"],
          optionalPermissions: ["host.sftp/write", "host.sftp/transfer"],
          defaultSize: { width: 1280, height: 780 },
          minSize: { width: 900, height: 560 },
        },
      ],
    },
    {
      environment: "test",
      catalogUrl: "https://desktop.example/catalog",
      allowedAppOrigins: ["https://modules.example"],
    },
    "https://desktop.example",
  );
  expect(app?.hostSftp).toBe(true);
  expect(app?.storageManagement).toBe("local-files");
});

it("allows host-terminal to declare hostSftp with optional host.sftp/read permission", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const validApp = {
    id: "host-terminal",
    name: "MistyBerry Terminal",
    description: "终端与底部 SFTP",
    icon: "mistyberry:host-terminal",
    version: "1.2.0",
    entryUrl: "https://modules.example/host-terminal/",
    protocolVersion: 1,
    hostTerminal: true,
    hostSftp: true,
    permissions: ["host.terminal/read"],
    optionalPermissions: ["host.terminal/connect", "host.sftp/read", "storage.local-file/read"],
    defaultSize: { width: 1180, height: 740 },
    minSize: { width: 880, height: 560 },
  };
  const [parsed] = parseCatalog({ apps: [validApp] }, config, "https://desktop.example");
  expect(parsed?.hostTerminal).toBe(true);
  expect(parsed?.hostSftp).toBe(true);
  expect(() =>
    parseCatalog({ apps: [{ ...validApp, id: "other-app" }] }, config, "https://desktop.example"),
  ).toThrow(/远程文件/);
  expect(() =>
    parseCatalog(
      { apps: [{ ...validApp, hostTerminal: false }] },
      config,
      "https://desktop.example",
    ),
  ).toThrow(/远程文件/);
  expect(() =>
    parseCatalog(
      { apps: [{ ...validApp, optionalPermissions: ["host.sftp/write"] }] },
      config,
      "https://desktop.example",
    ),
  ).toThrow(/远程文件/);
});

it("accepts scoped package iconUrl values and rejects untrusted origins or paths", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const base = {
    id: "custom-icon-app",
    name: "自定义图标应用",
    description: "包含自定义图标",
    icon: "assets/icon.svg",
    version: "1.0.0",
    entryUrl: "https://modules.example/packages/custom-icon-app/1.0.0/index.html",
    protocolVersion: 1,
    permissions: [],
    defaultSize: { width: 800, height: 600 },
    minSize: { width: 400, height: 300 },
  };
  const [accepted] = parseCatalog(
    {
      apps: [
        {
          ...base,
          iconUrl: "https://modules.example/packages/custom-icon-app/1.0.0/assets/icon.svg",
        },
      ],
    },
    config,
    "https://desktop.example",
  );
  expect(accepted?.iconUrl).toBe(
    "https://modules.example/packages/custom-icon-app/1.0.0/assets/icon.svg",
  );

  for (const iconUrl of [
    "https://evil.example/packages/custom-icon-app/1.0.0/assets/icon.svg",
    "https://modules.example/packages/other-app/1.0.0/assets/icon.svg",
    "https://modules.example/packages/custom-icon-app/1.0.0/app.js",
  ]) {
    expect(() =>
      parseCatalog({ apps: [{ ...base, iconUrl }] }, config, "https://desktop.example"),
    ).toThrow(/图标来源/);
  }
});

it("enforces required read permissions for hostPackages, hostFirewall, hostTerminal, hostDocker, hostMonitor and devWorkbench", () => {
  const config = {
    environment: "test",
    catalogUrl: "https://desktop.example/catalog",
    allowedAppOrigins: ["https://modules.example"],
  };
  const base = {
    id: "host-module",
    name: "宿主机模块",
    description: "宿主机与研发工作台能力",
    icon: "Terminal",
    version: "1.0.0",
    entryUrl: "https://modules.example/host-module/",
    protocolVersion: 1,
    defaultSize: { width: 1180, height: 740 },
    minSize: { width: 820, height: 520 },
  };
  for (const [capability, requiredRead, insufficient] of [
    ["hostPackages", "host.package/read", "host.package/manage"],
    ["hostFirewall", "host.firewall/read", "host.firewall/manage"],
    ["hostTerminal", "host.terminal/read", "host.terminal/connect"],
    ["hostDocker", "host.docker/read", "host.docker/manage"],
    ["hostMonitor", "host.monitor/read", "host.monitor/manage"],
    ["hostPorts", "host.ports/read", "host.ports/manage"],
    ["hostGateway", "host.gateway/read", "host.gateway/manage"],
    ["hostLogs", "host.logs/read", "host.logs/manage"],
    ["hostBackup", "host.backup/read", "host.backup/manage"],
    ["devWorkbench", "dev.project/read", "dev.session/execute"],
    ["devEditor", "dev.editor/read", "dev.editor/write"],
    ["devDatabase", "dev.database/read", "dev.database/query"],
    ["devApiClient", "dev.api/read", "dev.api/execute"],
    ["hostSftp", "host.sftp/read", "host.sftp/transfer"],
  ] as const) {
    const accepted = parseCatalog(
      {
        apps: [
          {
            ...base,
            id: `app-${capability.toLowerCase()}`,
            [capability]: true,
            permissions: [requiredRead],
            optionalPermissions: [insufficient],
          },
        ],
      },
      config,
      "https://desktop.example",
    );
    expect(accepted[0]?.[capability]).toBe(true);
    expect(() =>
      parseCatalog(
        {
          apps: [{ ...base, [capability]: true, permissions: [insufficient] }],
        },
        config,
        "https://desktop.example",
      ),
    ).toThrow(/读取权限/);
    expect(() =>
      parseCatalog(
        {
          apps: [{ ...base, [capability]: "true", permissions: [requiredRead] }],
        },
        config,
        "https://desktop.example",
      ),
    ).toThrow(/清单/);
  }
});

it("accepts null optional fields emitted by backend catalog JSON", () => {
  const config = {
    environment: "mistyberry-os",
    catalogUrl: "http://192.168.1.232:81/api/desktop/catalog",
    allowedAppOrigins: ["http://192.168.1.232:82"],
  };
  const [parsed] = parseCatalog(
    {
      items: [
        {
          id: "ai-playground",
          name: "AI 测试",
          description: "在线演练模型",
          icon: "mistyberry:ai-playground",
          version: "1.0.45",
          entryUrl: "http://192.168.1.232:82/system-packages/ai-playground/1.0.45/index.html",
          protocolVersion: 1,
          permissions: ["ai.model/read"],
          defaultSize: { width: 1260, height: 820 },
          minSize: { width: 760, height: 560 },
          packageName: null,
          menuId: null,
          permissionMode: null,
          selfService: null,
          personalProfile: null,
          aiManagement: "playground",
          mbpkgBackend: null,
          navigation: {
            visible: true,
            menuKey: null,
            iconBackground: null,
            sort: 20,
            categories: [
              { key: "ai", name: "AI 中心", icon: "Sparkles", iconBackground: null, sort: 20 },
            ],
          },
          widgets: [
            {
              id: "ai-usage-monitor",
              name: "AI 余量与账单",
              icon: "Gauge",
              defaultSize: { columns: 4, rows: 3 },
              minSize: { columns: 3, rows: 2 },
              maxSize: { columns: 6, rows: 4 },
              popover: null,
            },
          ],
          fileHandlers: [
            {
              id: "explain-file-with-ai",
              name: "用 AI 解读文件",
              icon: null,
              extensions: [".md"],
              supportsDirectories: false,
            },
          ],
          intents: [
            {
              id: "open-proxy-port",
              name: "反向代理",
              description: "在网关管理中预填上游端口",
            },
          ],
          commands: [
            {
              id: "open-new-tab",
              title: "新建调试标签",
              keywords: ["new", "tab"],
            },
          ],
        },
      ],
    },
    config,
    "http://192.168.1.232:81",
  );
  expect(parsed).toMatchObject({
    id: "ai-playground",
    aiManagement: "playground",
    widgets: [{ id: "ai-usage-monitor" }],
    fileHandlers: [{ id: "explain-file-with-ai" }],
    intents: [{ id: "open-proxy-port", name: "反向代理" }],
    commands: [{ id: "open-new-tab", title: "新建调试标签", keywords: ["new", "tab"] }],
  });
  expect(parsed?.permissionMode).toBeUndefined();
  expect(parsed?.mbpkgBackend).toBeUndefined();
});
