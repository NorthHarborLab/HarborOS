import { reply } from "../hostServices/nativeTest";
import type { DesktopHostGatewayMethod } from "@desktop/contracts";
import { afterEach, beforeEach, it, expect, vi } from "vitest";
import { createHostGatewayClient, dispatchHostGateway } from "@desktop/sdk";
import { canUseHostGateway, createHostGatewayBridge } from "./bridge";
import { request } from "../auth/api";
vi.mock("../auth/api", () => ({ request: vi.fn() }));
const read = "host.gateway/read",
  manage = "host.gateway/manage";
const granted = new Set<string>();
const controller = new AbortController();
const bridge = createHostGatewayBridge({
  signal: controller.signal,
  active: () => true,
  can: (permission) => granted.has(permission),
});
const client = createHostGatewayClient(
  async <T>(method: DesktopHostGatewayMethod, params: object) =>
    (await dispatchHostGateway(method, params, bridge)) as T,
);
beforeEach(() => {
  granted.add(read);
  granted.add(manage);
  vi.resetAllMocks();
});
afterEach(() => {
  vi.unstubAllGlobals();
});
it("rechecks installed capability, entry permission and session before returning data", async () => {
  const app = {
    id: "host-gateway",
    name: "MistyBerry Gateway",
    description: "",
    icon: "Box",
    protocolVersion: 1 as const,
    version: "1.1.0",
    entryUrl: "https://apps.test",
    permissions: [read],
    hostGateway: true,
    defaultSize: { width: 900, height: 500 },
    minSize: { width: 400, height: 300 },
  };
  expect(canUseHostGateway(app, app, [read], read)).toBe(true);
  expect(canUseHostGateway(app, { ...app, hostGateway: false }, [read], read)).toBe(false);
  expect(canUseHostGateway(app, app, [], read)).toBe(false);
  await expect(dispatchHostGateway("hostGateway.overview", {})).rejects.toMatchObject({
    code: "FORBIDDEN",
  });
  vi.mocked(request).mockResolvedValueOnce({});
  const pending = client.overview();
  granted.delete(read);
  await expect(pending).rejects.toMatchObject({ code: "FORBIDDEN" });
  await expect(client.overview()).rejects.toMatchObject({ code: "FORBIDDEN" });
  expect(request).toHaveBeenCalledTimes(1);
});

it("rejects malformed responses", async () => {
  reply("gateway/routes", {});
  await expect(client.overview()).rejects.toThrow();
});
const input = {
  name: "site",
  domain: "site.test",
  listenPort: 80,
  upstreamUrl: "http://127.0.0.1:3000",
};

const body = {
  name: input.name,
  domain: input.domain,
  upstreamUrl: input.upstreamUrl,
  pathPrefix: "/",
  tlsMode: "none",
  certSecretRef: null,
  preserveHost: true,
  websocketEnabled: true,
  enabled: true,
};
const route = { ...body, id: "9007199254740993", updatedAtMs: 1000 };
it("reads routes and translates site CRUD including versionless deletion", async () => {
  reply("gateway/routes", { items: [route] });
  reply("gateway/status", {
    hostAgentConnected: true,
    builtinActive: true,
    caddyVersion: "2.1",
    nginxInstalled: false,
  });
  reply("secrets", { items: [{ secretKey: "gateway", name: "Gateway" }] });
  const overview = await client.overview();
  expect(overview).toMatchObject({
    hostAgentConnected: true,
    builtinActive: true,
    caddyVersion: "2.1",
    secretOptions: [{ reference: "gateway", label: "Gateway" }],
  });
  expect(overview.sites[0]).toMatchObject({
    id: route.id,
    enableWebSocket: true,
    preserveHostHeader: true,
  });
  reply("gateway/routes", route, "POST", body);
  expect((await bridge.createSite(input)).id).toBe(route.id);
  reply("gateway/routes/" + route.id, route, "PUT", {
    ...body,
    tlsMode: "custom",
    certSecretRef: "ref",
  });
  await bridge.updateSite(route.id, {
    ...input,
    enableTls: true,
    certificateId: "ref",
    version: 1000,
  });
  reply("gateway/routes/" + route.id, undefined, "DELETE");
  expect(await client.deleteSite(route.id, 1000)).toEqual({ deleted: true });
});
it("renders config and reports probes without claiming a reload", async () => {
  reply("gateway/config-preview?engine=nginx", { engine: "nginx", configText: "server {\n}" });
  expect(await client.renderConfig("nginx")).toMatchObject({
    content: "server {\n}",
    activeSiteCount: 1,
  });
  reply("gateway/routes", { items: [route] });
  reply(
    "gateway/routes/" + route.id + "/probe",
    { healthy: true, statusCode: 200, latencyMs: 3, detail: "ok" },
    "POST",
  );
  expect(await client.apply("nginx")).toMatchObject({
    applied: false,
    reloaded: false,
    message: expect.stringContaining("200"),
  });
});
it("rejects competing writes and preserves conflicts", async () => {
  reply("gateway/routes", route, "POST", body);
  const first = bridge.createSite(input);
  await expect(bridge.createSite(input)).rejects.toMatchObject({ code: "BUSY" });
  await first;
  vi.mocked(request).mockRejectedValueOnce({ status: 409 });
  await expect(bridge.deleteSite(route.id, 1)).rejects.toMatchObject({ status: 409 });
});
it("denies manage without grant and rejects invalid fields before dispatch", async () => {
  granted.delete(manage);
  await expect(client.createSite(input)).rejects.toMatchObject({ code: "FORBIDDEN" });
  await expect(client.createSite({ ...input, domain: "bad;directive" })).rejects.toMatchObject({
    code: "INVALID_ARGUMENT",
  });
  await expect(client.createSite({ ...input, upstreamUrl: "file:///test" })).rejects.toMatchObject({
    code: "INVALID_ARGUMENT",
  });
  await expect(
    client.createSite({ ...input, requestHeaders: [{ name: "X-Bad", value: "a;b" }] }),
  ).rejects.toMatchObject({ code: "INVALID_ARGUMENT" });
  await expect(
    client.issueAcme({ name: "a", domains: ["*.test.com"], email: "not-an-email" }),
  ).rejects.toMatchObject({ code: "INVALID_ARGUMENT" });
  await expect(
    client.generateSelfSigned({ name: "a", domains: ["b"], validityDays: 3651 }),
  ).rejects.toMatchObject({ code: "INVALID_ARGUMENT" });
  await expect(client.deleteSite("../", 1)).rejects.toMatchObject({ code: "INVALID_ARGUMENT" });
  await expect(client.deleteSite("11", 0)).rejects.toMatchObject({ code: "INVALID_ARGUMENT" });
  expect(request).not.toHaveBeenCalled();
});
