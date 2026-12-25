import type {
  DesktopHostGateway,
  DesktopHostGatewayMethod,
  DesktopHostHeaderRule,
  DesktopHostProxyCorsPolicy,
  DesktopHostProxyRoute,
  DesktopSaveHostProxySiteInput,
} from "@desktop/contracts";
import { fields, invalid, positive, text, strings, optionalFlag, requireHost } from "./hostParams";

const domainPattern = /^(?:\*\.)?[a-zA-Z0-9][a-zA-Z0-9.-]*$/;
const headerNamePattern = /^[A-Za-z0-9-]+$/;
const secretRefPattern =
  /^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u;
const emailPattern = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export function createHostGatewayClient(
  call: <T>(method: DesktopHostGatewayMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostGateway {
  return {
    overview: () => call("hostGateway.overview", {}),
    renewalSchedule: () => call("hostGateway.renewalSchedule", {}),
    updateRenewalSchedule: (input) => call("hostGateway.updateRenewalSchedule", { input }),
    createSite: (input) => call("hostGateway.createSite", { input }),
    updateSite: (id, input) => call("hostGateway.updateSite", { id, input }),
    deleteSite: (id, version) => call("hostGateway.deleteSite", { id, version }),
    generateSelfSigned: (input) => call("hostGateway.generateSelfSigned", { input }),
    importCertificate: (input) => call("hostGateway.importCertificate", { input }),
    issueAcme: (input) => call("hostGateway.issueAcme", { input }, 120000),
    renewCertificate: (id, version) =>
      call("hostGateway.renewCertificate", { id, version }, 120000),
    updateCertificateRenewal: (id, input) =>
      call("hostGateway.updateCertificateRenewal", { id, input }),
    deleteCertificate: (id, version) => call("hostGateway.deleteCertificate", { id, version }),
    renderConfig: (engine) => call("hostGateway.renderConfig", { engine }),
    apply: (engine) => call("hostGateway.apply", { engine }, 60000),
  };
}
function snowflake(value: unknown) {
  return text(value, /^[1-9]\d{0,18}$/);
}
function secretRef(value: unknown) {
  const result = text(value, secretRefPattern);
  if (
    result.length > 256 ||
    result.split("/").some((segment) => !segment || segment === "." || segment === "..")
  )
    invalid();
  return result;
}
function upstream(value: unknown) {
  const url = text(value);
  if (!/^https?:\/\//i.test(url) || !URL.canParse(url) || /[\s{};]/.test(url)) invalid();
  return url;
}
function optionalStrings(
  value: unknown,
  validator?: (item: string) => boolean,
): string[] | null | undefined {
  if (value === undefined || value === null) return value;
  const arr = strings(value);
  if (validator && arr.some((item) => !validator(item))) invalid();
  return arr;
}
function headerRules(value: unknown): DesktopHostHeaderRule[] | null | undefined {
  if (value === undefined || value === null) return value;
  if (!Array.isArray(value) || value.length > 32) invalid();
  return value.map((entry) => {
    const p = fields(entry, "name", "value");
    return {
      name: text(p.name, headerNamePattern),
      value: text(p.value, /^[^\0\r\n"';{}$\\]+$/),
    };
  });
}
function corsPolicy(value: unknown): DesktopHostProxyCorsPolicy | null | undefined {
  if (value === undefined || value === null) return value;
  const p = fields(
    value,
    "enabled",
    "allowOrigins",
    "allowMethods",
    "allowHeaders",
    "allowCredentials",
  );
  return {
    enabled: optionalFlag(p.enabled),
    allowOrigins: optionalStrings(
      p.allowOrigins,
      (item) => item === "*" || /^https?:\/\//i.test(item),
    ),
    allowMethods: optionalStrings(p.allowMethods, (item) => /^[A-Z]+$/i.test(item)),
    allowHeaders: optionalStrings(
      p.allowHeaders,
      (item) => item === "*" || headerNamePattern.test(item),
    ),
    allowCredentials: optionalFlag(p.allowCredentials),
  };
}
function routeRules(value: unknown): DesktopHostProxyRoute[] | null | undefined {
  if (value === undefined || value === null) return value;
  if (!Array.isArray(value) || value.length > 32) invalid();
  return value.map((entry) => {
    const p = fields(
      entry,
      "pathPrefix",
      "upstreams",
      "stripPrefix",
      "enableWebSocket",
      "disableBuffering",
    );
    const upstreams = strings(p.upstreams).map(upstream);
    if (!upstreams.length || upstreams.length > 32) invalid();
    return {
      pathPrefix: text(p.pathPrefix, /^\/[^\s;{}'"\\$?#]*$/),
      upstreams,
      stripPrefix: optionalFlag(p.stripPrefix),
      enableWebSocket: optionalFlag(p.enableWebSocket),
      disableBuffering: optionalFlag(p.disableBuffering),
    };
  });
}
function site(raw: unknown, update: boolean) {
  const v = fields(
    raw,
    "name",
    "domain",
    "listenPort",
    "upstreamUrl",
    "enableTls",
    "forceHttps",
    "certificateId",
    "enableWebSocket",
    "maxBodySizeMb",
    "enabled",
    "description",
    "domainAliases",
    "extraUpstreams",
    "loadBalancingPolicy",
    "connectTimeoutSeconds",
    "readWriteTimeoutSeconds",
    "tlsSkipVerify",
    "preserveHostHeader",
    "disableBuffering",
    "enableHttp3",
    "enableCompression",
    "enableHsts",
    "allowCidrs",
    "denyCidrs",
    "cors",
    "requestHeaders",
    "responseHeaders",
    "routes",
    ...(update ? ["version"] : []),
  );
  const lb = v.loadBalancingPolicy;
  if (lb !== undefined && lb !== "round_robin" && lb !== "least_conn" && lb !== "ip_hash")
    invalid();
  const input: DesktopSaveHostProxySiteInput = {
    name: text(v.name),
    domain: text(v.domain, domainPattern),
    listenPort: positive(v.listenPort, 65535),
    upstreamUrl: upstream(v.upstreamUrl),
    enableTls: optionalFlag(v.enableTls),
    forceHttps: optionalFlag(v.forceHttps),
    certificateId: v.certificateId == null ? v.certificateId : snowflake(v.certificateId),
    enableWebSocket: optionalFlag(v.enableWebSocket),
    maxBodySizeMb: v.maxBodySizeMb === undefined ? undefined : positive(v.maxBodySizeMb),
    enabled: optionalFlag(v.enabled),
    description:
      v.description == null || v.description === "" ? v.description : text(v.description),
    domainAliases: optionalStrings(v.domainAliases, (item) => domainPattern.test(item)),
    extraUpstreams:
      v.extraUpstreams == null ? v.extraUpstreams : strings(v.extraUpstreams).map(upstream),
    loadBalancingPolicy: lb,
    connectTimeoutSeconds:
      v.connectTimeoutSeconds === undefined ? undefined : positive(v.connectTimeoutSeconds, 300),
    readWriteTimeoutSeconds:
      v.readWriteTimeoutSeconds === undefined
        ? undefined
        : positive(v.readWriteTimeoutSeconds, 3600),
    tlsSkipVerify: optionalFlag(v.tlsSkipVerify),
    preserveHostHeader: optionalFlag(v.preserveHostHeader),
    disableBuffering: optionalFlag(v.disableBuffering),
    enableHttp3: optionalFlag(v.enableHttp3),
    enableCompression: optionalFlag(v.enableCompression),
    enableHsts: optionalFlag(v.enableHsts),
    allowCidrs: optionalStrings(v.allowCidrs, (item) => /^[0-9a-fA-F.:/]+$/.test(item)),
    denyCidrs: optionalStrings(v.denyCidrs, (item) => /^[0-9a-fA-F.:/]+$/.test(item)),
    cors: corsPolicy(v.cors),
    requestHeaders: headerRules(v.requestHeaders),
    responseHeaders: headerRules(v.responseHeaders),
    routes: routeRules(v.routes),
  };
  return { input, version: v.version };
}
export async function dispatchHostGateway(
  method: DesktopHostGatewayMethod,
  raw: unknown,
  service?: DesktopHostGateway,
) {
  requireHost(service);
  switch (method) {
    case "hostGateway.overview":
      fields(raw);
      return service.overview();
    case "hostGateway.renewalSchedule":
      fields(raw);
      return service.renewalSchedule();
    case "hostGateway.updateRenewalSchedule": {
      const p = fields(
        fields(raw, "input").input,
        "enabled",
        "scheduleKind",
        "intervalSeconds",
        "cronExpression",
        "timeZoneId",
        "defaultRenewBeforeDays",
        "revision",
      );
      if (typeof p.enabled !== "boolean") invalid();
      if (p.scheduleKind !== "interval" && p.scheduleKind !== "cron") invalid();
      return service.updateRenewalSchedule({
        enabled: p.enabled,
        scheduleKind: p.scheduleKind,
        intervalSeconds: positive(p.intervalSeconds, 31_536_000),
        cronExpression:
          p.cronExpression === null || p.cronExpression === "" ? null : text(p.cronExpression),
        timeZoneId: text(p.timeZoneId),
        defaultRenewBeforeDays: positive(p.defaultRenewBeforeDays, 90),
        revision: p.revision == null || p.revision === "" ? null : text(p.revision),
      });
    }
    case "hostGateway.createSite":
      return service.createSite(site(fields(raw, "input").input, false).input);
    case "hostGateway.updateSite": {
      const p = fields(raw, "id", "input");
      const { input, version } = site(p.input, true);
      return service.updateSite(snowflake(p.id), { ...input, version: positive(version) });
    }
    case "hostGateway.deleteSite":
    case "hostGateway.deleteCertificate": {
      const p = fields(raw, "id", "version"),
        id = snowflake(p.id),
        version = positive(p.version);
      return method === "hostGateway.deleteSite"
        ? service.deleteSite(id, version)
        : service.deleteCertificate(id, version);
    }
    case "hostGateway.generateSelfSigned": {
      const p = fields(fields(raw, "input").input, "name", "domains", "validityDays");
      const domains = strings(p.domains);
      if (!domains.length) invalid();
      return service.generateSelfSigned({
        name: text(p.name),
        domains,
        validityDays: p.validityDays === undefined ? undefined : positive(p.validityDays, 3650),
      });
    }
    case "hostGateway.importCertificate": {
      const p = fields(fields(raw, "input").input, "name", "certificatePem", "privateKeyPem");
      return service.importCertificate({
        name: text(p.name),
        certificatePem: text(p.certificatePem, /^[^\0]+$/),
        privateKeyPem: text(p.privateKeyPem, /^[^\0]+$/),
      });
    }
    case "hostGateway.issueAcme": {
      const p = fields(
        fields(raw, "input").input,
        "name",
        "domains",
        "email",
        "provider",
        "challengeType",
        "dnsProvider",
        "dnsSecretReference",
        "autoRenew",
        "renewBeforeDays",
      );
      const domains = strings(p.domains);
      if (!domains.length || domains.some((d) => !domainPattern.test(d))) invalid();
      const provider = p.provider;
      if (
        provider !== undefined &&
        provider !== "letsencrypt" &&
        provider !== "letsencrypt-staging"
      )
        invalid();
      const challengeType = p.challengeType;
      if (challengeType !== undefined && challengeType !== "http-01" && challengeType !== "dns-01")
        invalid();
      const dnsProvider = p.dnsProvider;
      if (
        dnsProvider !== undefined &&
        dnsProvider !== null &&
        dnsProvider !== "cloudflare" &&
        dnsProvider !== "aliyun" &&
        dnsProvider !== "dnspod"
      )
        invalid();
      return service.issueAcme({
        name: text(p.name),
        domains,
        email: text(p.email, emailPattern),
        provider,
        challengeType,
        dnsProvider,
        dnsSecretReference:
          p.dnsSecretReference == null || p.dnsSecretReference === ""
            ? null
            : secretRef(p.dnsSecretReference),
        autoRenew: optionalFlag(p.autoRenew),
        renewBeforeDays:
          p.renewBeforeDays === undefined ? undefined : positive(p.renewBeforeDays, 89),
      });
    }
    case "hostGateway.renewCertificate": {
      const p = fields(raw, "id", "version");
      return service.renewCertificate(
        snowflake(p.id),
        p.version === undefined ? undefined : positive(p.version),
      );
    }
    case "hostGateway.updateCertificateRenewal": {
      const p = fields(raw, "id", "input");
      const input = fields(p.input, "autoRenew", "renewBeforeDays", "version");
      if (typeof input.autoRenew !== "boolean") invalid();
      return service.updateCertificateRenewal(snowflake(p.id), {
        autoRenew: input.autoRenew,
        renewBeforeDays: positive(input.renewBeforeDays, 89),
        version: positive(input.version),
      });
    }
    case "hostGateway.apply":
    case "hostGateway.renderConfig": {
      const { engine } = fields(raw, "engine");
      if (engine !== "builtin" && engine !== "caddy" && engine !== "nginx") invalid();
      return method === "hostGateway.apply" ? service.apply(engine) : service.renderConfig(engine);
    }
    default:
      return invalid();
  }
}
