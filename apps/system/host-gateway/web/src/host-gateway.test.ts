import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { afterEach, describe, expect, it, vi } from "vitest";
import { setDesktopLocale, type DesktopHostGateway } from "@mistyberry/desktop-sdk";
import {
  applyConfig,
  buildConfirmationPrompt,
  confirmChange,
  gatewayError,
  saveSite,
} from "./host-gateway/api";
import { getCertificateColumns, getSiteColumns } from "./host-gateway/definitions/columns";
import { engineApplyLabel, engineLabel } from "./host-gateway/definitions/constants";
import {
  acmeCertInput,
  siteDraft,
  siteInput,
  selfSignedInput,
  pemInput,
  proxyIntent,
} from "./host-gateway/definitions/fields";
import type { Site, Certificate } from "./host-gateway/definitions/types";

const site: Site = {
  id: "9223372036854775806",
  name: "内部站点",
  domain: "dev.example.com",
  listenPort: 8443,
  upstreamUrl: "http://127.0.0.1:3000",
  enableTls: true,
  forceHttps: true,
  certificateId: "9007199254740993",
  certificateName: "开发证书",
  enableWebSocket: false,
  maxBodySizeMb: 12,
  enabled: true,
  description: "说明",
  version: 8,
  updatedAt: "2026-12-20T08:00:00Z",
  domainAliases: ["alias.example.com"],
  extraUpstreams: ["http://127.0.0.1:3001"],
  loadBalancingPolicy: "least_conn",
  connectTimeoutSeconds: 15,
  readWriteTimeoutSeconds: 120,
  tlsSkipVerify: true,
  preserveHostHeader: true,
  disableBuffering: true,
  enableHttp3: true,
  enableCompression: true,
  enableHsts: true,
  allowCidrs: ["10.0.0.0/8"],
  denyCidrs: ["203.0.113.0/24"],
  cors: {
    enabled: true,
    allowOrigins: ["https://app.example.com"],
    allowMethods: ["GET", "POST", "OPTIONS"],
    allowHeaders: ["Authorization", "Content-Type"],
    allowCredentials: true,
  },
  requestHeaders: [{ name: "X-Gateway", value: "mistyberry" }],
  responseHeaders: [{ name: "X-Frame-Options", value: "SAMEORIGIN" }],
  routes: [
    {
      pathPrefix: "/api",
      upstreams: ["http://127.0.0.1:4000"],
      stripPrefix: true,
      enableWebSocket: true,
      disableBuffering: true,
    },
  ],
};
const cert: Certificate = {
  id: "9007199254740993",
  name: "开发证书",
  domains: [site.domain],
  issuer: "测试",
  subject: "测试",
  sourceKind: "acme",
  thumbprintSha256: "AB".repeat(32),
  notBefore: site.updatedAt,
  notAfter: "2027-12-20T08:00:00Z",
  daysRemaining: 60,
  isExpired: false,
  version: 3,
  createdAt: site.updatedAt,
  autoRenew: true,
  renewBeforeDays: 30,
  acmeProvider: "letsencrypt",
  acmeEmail: "ops@example.com",
  acmeChallengeType: "dns-01",
  acmeDnsProvider: "cloudflare",
  acmeDnsSecretReference: "secrets/dns/cloudflare",
  lastRenewedAt: site.updatedAt,
  lastRenewalError: null,
};
function gateway(): DesktopHostGateway {
  return {
    overview: vi.fn(),
    createSite: vi.fn(),
    updateSite: vi.fn(),
    deleteSite: vi.fn(),
    generateSelfSigned: vi.fn(),
    importCertificate: vi.fn(),
    issueAcme: vi.fn(),
    renewCertificate: vi.fn(),
    updateCertificateRenewal: vi.fn(),
    deleteCertificate: vi.fn(),
    renderConfig: vi.fn(),
    apply: vi.fn(),
    renewalSchedule: vi.fn(),
    updateRenewalSchedule: vi.fn(),
  };
}

describe("端口联动", () => {
  it("从桌面启动参数预填回环地址和建议域名，并保留新建默认值", () => {
    const intent = proxyIntent({
      intent: "open-proxy-port",
      upstreamPort: 5173,
      suggestedDomain: " demo.local ",
    });
    expect(siteDraft(undefined, intent)).toMatchObject({
      domain: "demo.local",
      upstreamUrl: "http://127.0.0.1:5173",
      listenPort: 80,
      maxBodySizeMb: 50,
      enableWebSocket: true,
      enabled: true,
      loadBalancingPolicy: "round_robin",
      preserveHostHeader: true,
      enableCompression: true,
    });
  });
  it("未指定域名时允许手工填写", () => {
    const draft = siteDraft(
      undefined,
      proxyIntent({ intent: "open-proxy-port", upstreamPort: 65535 }),
    );
    expect(draft.domain).toBe("");
    expect(draft.upstreamUrl).toBe("http://127.0.0.1:65535");
  });
  it.each([0, -1, 1.5, 65536, "3000/path"])("拒绝无效端口 %s", (upstreamPort) => {
    expect(proxyIntent({ intent: "open-proxy-port", upstreamPort })).toBeUndefined();
  });
  it("忽略其它应用的意图", () =>
    expect(proxyIntent({ intent: "focus-port", port: 3000 })).toBeUndefined());
});

describe("站点写入与高级策略校验", () => {
  it("创建仅发送输入字段，空说明变为 null", async () => {
    const api = gateway();
    const draft = { ...siteDraft(site), domain: " demo.dev.local ", description: " " };
    await saveSite(api, draft);
    expect(api.createSite).toHaveBeenCalledWith({
      ...draft,
      domain: "demo.dev.local",
      description: null,
    });
    const [input] = vi.mocked(api.createSite).mock.calls[0]!;
    expect(input).not.toHaveProperty("id");
    expect(input).not.toHaveProperty("version");
    expect(input).not.toHaveProperty("certificateName");
    expect(input).not.toHaveProperty("updatedAt");
  });
  it("支持泛域名并拒绝不合法域名", () => {
    expect(siteInput({ ...siteDraft(site), domain: "*.example.com" }).domain).toBe("*.example.com");
    for (const domain of [
      "example.com;",
      "host\nheader",
      "a..b",
      "a/b",
      "dev.local:443",
      "*.local",
      "a.*.com",
      "a".repeat(64) + ".com",
    ]) {
      expect(() => siteInput({ ...siteDraft(site), domain })).toThrow(/域名/);
    }
  });
  it("关闭 TLS 时清理证书、HTTP/3、HSTS 和强制 HTTPS", () => {
    const draft = { ...siteDraft(site), enableTls: false };
    expect(siteInput(draft)).toMatchObject({
      certificateId: null,
      forceHttps: false,
      enableHttp3: false,
      enableHsts: false,
      listenPort: 8443,
    });
    expect(draft.certificateId).toBe(cert.id);
  });
  it("拦截非法请求头、CORS 凭据通配源与非法子路由", () => {
    expect(() =>
      siteInput({ ...siteDraft(site), requestHeaders: [{ name: "Host", value: "evil" }] }),
    ).toThrow(/请求头/);
    expect(() =>
      siteInput({ ...siteDraft(site), requestHeaders: [{ name: "X-A", value: "a;return" }] }),
    ).toThrow(/请求头/);
    expect(() =>
      siteInput({
        ...siteDraft(site),
        cors: {
          ...siteDraft(site).cors,
          enabled: true,
          allowOrigins: ["*"],
          allowCredentials: true,
        },
      }),
    ).toThrow(/CORS/);
    expect(() =>
      siteInput({
        ...siteDraft(site),
        routes: [
          {
            pathPrefix: "../admin",
            upstreams: ["http://127.0.0.1:4000"],
            stripPrefix: false,
            enableWebSocket: true,
            disableBuffering: false,
          },
        ],
      }),
    ).toThrow(/子路由/);
  });
  it("停用操作沿用原字符串 ID、数字版本和其它字段", async () => {
    const api = gateway();
    await confirmChange(api, { kind: "toggle", target: site });
    expect(api.updateSite).toHaveBeenCalledWith(site.id, {
      ...siteDraft(site),
      enabled: false,
      version: 8,
    });
    expect(site.enabled).toBe(true);
  });
  it("删除站点使用站点自身的版本", async () => {
    const api = gateway();
    await confirmChange(api, { kind: "deleteSite", target: site });
    expect(api.deleteSite).toHaveBeenCalledWith(site.id, 8);
    expect(api.deleteCertificate).not.toHaveBeenCalled();
  });
  it("409 时提示刷新，不自动覆盖", async () => {
    const api = gateway();
    vi.mocked(api.updateSite).mockRejectedValue({ status: 409 });
    await expect(saveSite(api, siteDraft(site), site)).rejects.toEqual({ status: 409 });
    expect(gatewayError({ status: 409 })).toContain("刷新");
    expect(api.updateSite).toHaveBeenCalledTimes(1);
  });
});

describe("ACME 与证书库", () => {
  it("HTTP-01 拒绝泛域名，DNS-01 要求密钥引用且放行泛域名", () => {
    expect(() =>
      acmeCertInput({
        name: "wildcard",
        domainsText: "*.example.com",
        email: "ops@example.com",
        provider: "letsencrypt",
        challengeType: "http-01",
        dnsProvider: "cloudflare",
        dnsSecretReference: "",
        autoRenew: true,
        renewBeforeDays: 30,
      }),
    ).toThrow(/DNS-01/);
    expect(() =>
      acmeCertInput({
        name: "wildcard",
        domainsText: "*.example.com",
        email: "ops@example.com",
        provider: "letsencrypt",
        challengeType: "dns-01",
        dnsProvider: "cloudflare",
        dnsSecretReference: "dns/../path",
        autoRenew: true,
        renewBeforeDays: 30,
      }),
    ).toThrow(/密钥库/);
    expect(
      acmeCertInput({
        name: "wildcard",
        domainsText: "example.com, *.example.com",
        email: "ops@example.com",
        provider: "letsencrypt-staging",
        challengeType: "dns-01",
        dnsProvider: "cloudflare",
        dnsSecretReference: "dns/cf",
        autoRenew: true,
        renewBeforeDays: 25,
      }),
    ).toEqual({
      name: "wildcard",
      domains: ["example.com", "*.example.com"],
      email: "ops@example.com",
      provider: "letsencrypt-staging",
      challengeType: "dns-01",
      dnsProvider: "cloudflare",
      dnsSecretReference: "dns/cf",
      autoRenew: true,
      renewBeforeDays: 25,
    });
  });
  it("支持切换证书自动续期开关", async () => {
    const api = gateway();
    await confirmChange(api, { kind: "toggleAutoRenew", target: cert });
    expect(api.updateCertificateRenewal).toHaveBeenCalledWith(cert.id, {
      autoRenew: false,
      renewBeforeDays: 30,
      version: 3,
    });
  });
  it("拆分、去重并保留 DNS、IPv4 与 IPv6 SAN", () => {
    expect(selfSignedInput(" 开发 ", "demo.local，127.0.0.1\n::1, demo.local", 3650)).toEqual({
      name: "开发",
      domains: ["demo.local", "127.0.0.1", "::1"],
      validityDays: 3650,
    });
  });
  it("导入保留 PEM 内部换行，拒绝不完整内容", () => {
    const certificatePem = "-----BEGIN CERTIFICATE-----\nexample\n-----END CERTIFICATE-----";
    const privateKeyPem = "-----BEGIN EC PRIVATE KEY-----\nexample\n-----END EC PRIVATE KEY-----";
    expect(pemInput("导入", certificatePem, privateKeyPem)).toEqual({
      name: "导入",
      certificatePem,
      privateKeyPem,
    });
    expect(() => pemInput("导入", certificatePem, " ")).toThrow(/私钥/);
    expect(() => pemInput("导入", " ", privateKeyPem)).toThrow(/证书/);
  });
  it("区分证书引用冲突和版本冲突", async () => {
    const api = gateway();
    const error = { status: 409, code: "gateway_certificate_in_use" };
    vi.mocked(api.deleteCertificate).mockRejectedValue(error);
    await expect(confirmChange(api, { kind: "deleteCertificate", target: cert })).rejects.toBe(
      error,
    );
    expect(api.deleteCertificate).toHaveBeenCalledWith(cert.id, 3);
    expect(gatewayError(error)).toContain("解除关联");
  });
});

describe("三引擎配置应用", () => {
  function setup() {
    const hostGateway = gateway();
    const sudo = {
      status: vi.fn(),
      revoke: vi.fn(),
      requestElevation: vi.fn().mockResolvedValue({ elevated: true }),
    };
    return { hostGateway, sudo };
  }
  it("内置引擎直接热更新，不请求桌面提权", async () => {
    const client = setup();
    const apply = vi
      .mocked(client.hostGateway.apply)
      .mockResolvedValue({ engine: "builtin", applied: true, reloaded: true, message: "已启动" });
    await expect(applyConfig(client, "builtin", () => true)).resolves.toBe("已启动");
    expect(apply).toHaveBeenCalledWith("builtin");
    expect(client.sudo.requestElevation).not.toHaveBeenCalled();
  });
  it("外部引擎仅在明确要求验证时请求桌面提权，完成后沿用原引擎", async () => {
    const client = setup();
    const apply = vi
      .mocked(client.hostGateway.apply)
      .mockRejectedValueOnce({ code: "sudo_elevation_required" })
      .mockResolvedValue({ engine: "nginx", applied: true, reloaded: true, message: "已重载" });
    await expect(applyConfig(client, "nginx", () => true)).resolves.toBe("已重载");
    expect(apply.mock.calls).toEqual([["nginx"], ["nginx"]]);
    expect(client.sudo.requestElevation).toHaveBeenCalledOnce();
  });
  it("禁止提权时不重试", async () => {
    const client = setup();
    const apply = vi
      .mocked(client.hostGateway.apply)
      .mockRejectedValue({ code: "sudo_not_permitted" });
    await expect(applyConfig(client, "caddy", () => true)).rejects.toMatchObject({
      code: "sudo_not_permitted",
    });
    expect(apply).toHaveBeenCalledOnce();
    expect(client.sudo.requestElevation).not.toHaveBeenCalled();
  });
});

describe("宿主级确认提示、双语切换与设计规范门禁", () => {
  afterEach(() => {
    setDesktopLocale("zh-CN");
  });

  it("为站点删除、停用、证书删除与自动续期生成匹配的宿主确认契约并支持双语", () => {
    const deleteSpec = buildConfirmationPrompt({ kind: "deleteSite", target: site });
    expect(deleteSpec.destructive).toBe(true);
    expect(deleteSpec.title).toBe("删除站点");
    expect(deleteSpec.content).toContain(site.name);

    const toggleSpec = buildConfirmationPrompt({ kind: "toggle", target: site });
    expect(toggleSpec.destructive).toBe(false);
    expect(toggleSpec.confirmLabel).toBe("停用");

    setDesktopLocale("en-US");
    const enCertDelete = buildConfirmationPrompt({ kind: "deleteCertificate", target: cert });
    expect(enCertDelete.destructive).toBe(true);
    expect(enCertDelete.title).toBe("Delete Certificate");
    expect(enCertDelete.confirmLabel).toBe("Delete");

    const enAutoRenew = buildConfirmationPrompt({ kind: "toggleAutoRenew", target: cert });
    expect(enAutoRenew.confirmLabel).toBe("Disable renewal");
    expect(engineLabel("builtin")).toBe("MistyBerry Built-in (.NET)");
    expect(engineApplyLabel("builtin")).toBe("Built-in");
    expect(getSiteColumns()[0]?.title).toBe("Site Name");
    expect(getCertificateColumns()[0]?.title).toBe("Certificate Name");
    expect(gatewayError({ status: 409, code: "gateway_certificate_in_use" })).toContain("Unbind");
  });

  it("源码零手写提示条、零原生弹窗、零重复 h1、零硬编码颜色与零裸调受限 Web API", () => {
    const srcRoot = fileURLToPath(new URL(".", import.meta.url));
    function walk(dir: string): string[] {
      const files: string[] = [];
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = join(dir, entry.name);
        if (entry.isDirectory()) files.push(...walk(full));
        else if (!full.endsWith(".test.ts")) files.push(full);
      }
      return files;
    }

    const files = walk(srcRoot);
    expect(files.length).toBeGreaterThan(10);

    const bannedTokens = [
      "FeedbackToast",
      "useToastFeedback",
      "window.alert",
      "window.confirm",
      'role="alert"',
      "banner",
      "<h1",
      "crypto.randomUUID",
      "navigator.clipboard",
    ];

    for (const file of files) {
      const text = readFileSync(file, "utf8");
      for (const token of bannedTokens) {
        expect(text, `${file} contains banned token ${token}`).not.toContain(token);
      }
      if (file.endsWith(".vue") || file.endsWith(".css")) {
        expect(text, `${file} contains hardcoded hex/rgb/hsl color`).not.toMatch(
          /#[0-9a-fA-F]{3,8}\b|\b(?:rgb|rgba|hsl|hsla)\s*\(/,
        );
      }
    }
  });
});
