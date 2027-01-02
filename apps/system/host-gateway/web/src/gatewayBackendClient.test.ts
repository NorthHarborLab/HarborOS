import { beforeEach, describe, expect, it, vi } from "vitest";
import { createDesktopClient } from "@mistyberry/desktop-sdk";
import { createGatewayClient } from "./gatewayBackendClient";

vi.mock("@mistyberry/desktop-sdk", () => ({ createDesktopClient: vi.fn() }));

const request = vi.fn();
const stopWindow = vi.fn();
const stopIntent = vi.fn();
type Subscribe = (listener: (event: object) => void) => () => void;
const onWindowOpened = vi.fn<Subscribe>(() => stopWindow);
const onReceive = vi.fn<Subscribe>(() => stopIntent);

beforeEach(() => {
  vi.clearAllMocks();
  request.mockResolvedValue({ status: 200, bodyText: '{"deleted":true}' });
  vi.mocked(createDesktopClient).mockReturnValue({
    appBackend: { request },
    permissions: {},
    onWindowOpened,
    intents: { onReceive },
  } as unknown as ReturnType<typeof createDesktopClient>);
});

describe("Gateway backend adapter", () => {
  it("uses the private backend and preserves versions and IDs", async () => {
    const client = createGatewayClient();
    expect(await client.permissions.can("host.gateway", "manage")).toBe(true);
    const api = client.hostGateway;
    await api.overview();
    await api.renderConfig("nginx");
    await api.updateCertificateRenewal("a/b", { autoRenew: true, renewBeforeDays: 14, version: 1 });
    await api.renewalSchedule();
    expect(await api.deleteSite("9223372036854775806", 3)).toEqual({ deleted: true });
    expect(request.mock.calls.map(([input]) => input)).toEqual([
      { method: "GET", path: "/overview" },
      { method: "POST", path: "/render-config", body: { engine: "nginx" } },
      {
        method: "PUT",
        path: "/certificates/a%2Fb/renewal",
        body: { autoRenew: true, renewBeforeDays: 14, version: 1 },
      },
      { method: "GET", path: "/renewal-schedule" },
      { method: "DELETE", path: "/sites/9223372036854775806", query: { version: 3 } },
    ]);
  });

  it("preserves backend errors for sudo retries and conflicts", async () => {
    const api = createGatewayClient().hostGateway;
    request.mockResolvedValueOnce({
      status: 403,
      bodyText: '{"code":"sudo_elevation_required","message":"Elevation required"}',
    });
    await expect(api.apply("caddy")).rejects.toMatchObject({
      status: 403,
      code: "sudo_elevation_required",
      message: "Elevation required",
    });
    request.mockResolvedValueOnce({ status: 502, bodyText: "Bad Gateway" });
    await expect(api.overview()).rejects.toMatchObject({ status: 502, code: "http_502" });
  });

  it("handles both window and intent events and unsubscribes both", () => {
    const listener = vi.fn();
    const stop = createGatewayClient().onWindowOpened(listener);
    const params = { intent: "open-proxy-port", upstreamPort: 3000 };
    const [open] = onWindowOpened.mock.calls[0]!;
    const [receive] = onReceive.mock.calls[0]!;
    open(params);
    receive({ intent: "open-workspace", payload: {} });
    receive({ intent: params.intent, payload: { upstreamPort: 3000 } });
    expect(listener.mock.calls).toEqual([[params], [params]]);
    stop();
    expect(stopWindow).toHaveBeenCalledOnce();
    expect(stopIntent).toHaveBeenCalledOnce();
  });
});
