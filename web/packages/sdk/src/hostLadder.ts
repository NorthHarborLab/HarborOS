import type { DesktopHostLadder, DesktopHostLadderMethod, LadderPolicy } from "@desktop/contracts";
function invalid(): never {
  throw Object.assign(new Error("分流请求参数无效"), { status: 400, code: "INVALID_ARGUMENT" });
}
function record(v: unknown): v is Record<string, unknown> {
  return typeof v === "object" && v !== null && !Array.isArray(v);
}
function strings(v: unknown): v is string[] {
  return Array.isArray(v) && v.every((x) => typeof x === "string");
}
function list(v: unknown, test: (v: Record<string, unknown>) => boolean) {
  return Array.isArray(v) && v.length <= 4096 && v.every((x) => record(x) && test(x));
}
function policy(v: unknown): v is LadderPolicy {
  if (!record(v) || !record(v.settings)) return false;
  const s = v.settings;
  return (
    ["tun", "ipv6", "dns", "fakeIp"].every((k) => typeof s[k] === "boolean") &&
    Number.isInteger(s.mixedPort) &&
    typeof s.outbound === "string" &&
    typeof s.resolver === "string" &&
    strings(s.exclusions) &&
    (s.lanCidr === undefined || typeof s.lanCidr === "string") &&
    (s.desktopProxy === undefined || typeof s.desktopProxy === "boolean") &&
    (v.schema === undefined || v.schema === 1 || v.schema === 2) &&
    (v.sets == null ||
      list(v.sets, (x) => strings([x.id, x.name, x.kind]) && strings(x.entries))) &&
    (v.dnsPolicy == null ||
      (record(v.dnsPolicy) &&
        strings(v.dnsPolicy.servers) &&
        strings(v.dnsPolicy.bootstrap) &&
        list(
          v.dnsPolicy.rules,
          (r) => strings([r.kind, r.value, r.outbound]) && strings(r.servers),
        ))) &&
    list(v.bindings, (b) => strings([b.name, b.path, b.outbound])) &&
    list(v.groups, (g) => strings([g.name, g.mode]) && strings(g.members)) &&
    list(
      v.rules,
      (r) =>
        strings([r.name, r.outbound]) &&
        typeof r.enabled === "boolean" &&
        typeof r.matchAll === "boolean" &&
        list(r.conditions, (c) => strings([c.kind, c.value]) && typeof c.negate === "boolean"),
    )
  );
}
export async function dispatchHostLadder(
  method: DesktopHostLadderMethod,
  raw: unknown,
  capability?: DesktopHostLadder,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("未启用分流管理能力"), { status: 403, code: "FORBIDDEN" });
  if (!record(raw)) return invalid();
  const { version, id, action, pending, name, interval, subscription, data } = raw;
  switch (method) {
    case "hostLadder.state":
      return capability.state();
    case "hostLadder.refreshSchedule":
      return capability.refreshSchedule();
    case "hostLadder.updateRefreshSchedule": {
      const input = raw.input;
      if (!record(input)) return invalid();
      const {
        autoRefreshEnabled,
        scheduleKind,
        intervalSeconds,
        cronExpression,
        timeZoneId,
        revision,
      } = input;
      if (
        typeof autoRefreshEnabled !== "boolean" ||
        (scheduleKind !== "interval" && scheduleKind !== "cron") ||
        typeof intervalSeconds !== "number" ||
        !Number.isSafeInteger(intervalSeconds) ||
        intervalSeconds < 60 ||
        intervalSeconds > 31_536_000 ||
        (cronExpression !== null && typeof cronExpression !== "string") ||
        typeof timeZoneId !== "string" ||
        !timeZoneId.trim() ||
        (revision !== undefined && revision !== null && typeof revision !== "string")
      )
        return invalid();
      return capability.updateRefreshSchedule({
        autoRefreshEnabled,
        scheduleKind,
        intervalSeconds,
        cronExpression: cronExpression === null || !cronExpression.trim() ? null : cronExpression,
        timeZoneId: timeZoneId.trim(),
        revision: revision ?? null,
      });
    }
    case "hostLadder.snapshot":
      return capability.snapshot();
    case "hostLadder.logs":
      return capability.logs();
    case "hostLadder.connections":
      return capability.connections();
    case "hostLadder.test":
      return typeof id === "string" ? capability.test(id) : invalid();
    case "hostLadder.disconnect":
      return typeof id === "string" ? capability.disconnect(id) : invalid();
  }
  if (typeof version !== "number" || !Number.isSafeInteger(version) || version < 0)
    return invalid();
  switch (method) {
    case "hostLadder.preview":
      return capability.preview(version);
    case "hostLadder.evaluate":
    case "hostLadder.dnsPreview":
    case "hostLadder.dnsTest": {
      const p = raw.probe;
      if (
        !record(p) ||
        !strings([p.path, p.host, p.ip, p.source, p.network, p.uid]) ||
        !Number.isInteger(p.port)
      )
        return invalid();
      const input = {
        version,
        probe: {
          path: String(p.path),
          host: String(p.host),
          source: String(p.source),
          ip: String(p.ip),
          network: String(p.network),
          uid: String(p.uid),
          port: Number(p.port),
        },
      };
      if (method === "hostLadder.dnsTest") return capability.dnsTest(input);
      if (method === "hostLadder.dnsPreview") return capability.dnsPreview(input);
      return capability.evaluate(input);
    }
    case "hostLadder.validate":
      return policy(raw.policy) ? capability.validate({ version, policy: raw.policy }) : invalid();
    case "hostLadder.refreshSet":
      return typeof id === "string" ? capability.refreshSet({ version, id }) : invalid();
    case "hostLadder.importSet": {
      const { kind, remote } = raw;
      if (
        typeof id !== "string" ||
        typeof data !== "string" ||
        typeof name !== "string" ||
        typeof kind !== "string" ||
        typeof remote !== "boolean" ||
        typeof interval !== "number" ||
        !Number.isInteger(interval)
      )
        return invalid();
      return capability.importSet({ version, id, name, data, interval, kind, remote });
    }
    case "hostLadder.save":
      return policy(raw.policy) ? capability.save({ version, policy: raw.policy }) : invalid();
    case "hostLadder.remove":
      return typeof id === "string" ? capability.remove({ version, id }) : invalid();
    case "hostLadder.importNodes":
      return typeof name === "string" &&
        typeof interval === "number" &&
        typeof subscription === "string" &&
        typeof data === "string" &&
        data.length <= 1048576
        ? capability.importNodes({ version, name, interval, subscription, data })
        : invalid();
    case "hostLadder.control":
      return typeof pending === "string" &&
        (action === "apply" || action === "stop" || action === "confirm" || action === "rollback")
        ? capability.control({ version, action, pending })
        : invalid();
    default:
      return invalid();
  }
}
