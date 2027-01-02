import { describe, expect, it, vi } from "vitest";
import { createHostDockerModuleApi, type DesktopClientInstance } from "./api";
import { locale, t } from "./i18n";

function fixture(elevated = false) {
  const appBackend = {
    request: vi.fn().mockResolvedValue({ status: 200, json: () => ({ succeeded: true }) }),
    openEventStream: vi.fn(),
    openWebSocket: vi.fn(),
  };
  const sudo = { requestElevation: vi.fn().mockResolvedValue({ elevated: true }) };
  const api = createHostDockerModuleApi({
    client: { appBackend, sudo } as unknown as DesktopClientInstance,
    isCurrentlyElevated: () => elevated,
    onSudoStatus: vi.fn(),
  });
  return { api, appBackend, sudo };
}

describe("MistyBerry Docker backend bridge", () => {
  it("opens log streams without prompting and elevates before connecting a terminal", async () => {
    const { api, appBackend, sudo } = fixture();
    await api.followLogs("abc", { tail: 200 });
    expect(appBackend.openEventStream).toHaveBeenCalledWith("/containers/abc/logs/stream", {
      query: { tail: 200 },
    });
    expect(sudo.requestElevation).not.toHaveBeenCalled();
    await api.openTerminal("abc", "test", { shell: "/bin/sh" });
    expect(sudo.requestElevation).toHaveBeenCalledBefore(appBackend.openWebSocket);
    expect(appBackend.openWebSocket).toHaveBeenCalledWith("/containers/abc/terminal", {
      query: { shell: "/bin/sh" },
    });
  });

  it("preserves the backend error code and retries a stale elevation only once", async () => {
    const { api, appBackend, sudo } = fixture(true);
    appBackend.request.mockResolvedValue({
      status: 403,
      bodyText: '{"code":"sudo_elevation_required","message":"Elevate"}',
    });
    await expect(api.containerAction("abc", "test", { action: "stop" })).rejects.toMatchObject({
      code: "sudo_elevation_required",
      status: 403,
    });
    expect(appBackend.request).toHaveBeenCalledTimes(2);
    expect(sudo.requestElevation).toHaveBeenCalledTimes(1);
  });

  it("keeps file grant tokens out of request paths and query strings", async () => {
    const { api, appBackend } = fixture();
    await api.importCompose("grant");
    const [request] = appBackend.request.mock.calls[0]!;
    expect(request).toMatchObject({
      path: "/compose/import",
      method: "POST",
      body: { token: "grant" },
    });
    expect(request.query).toBeUndefined();
  });

  it("switches languages while preserving dynamic text", () => {
    try {
      locale.value = "en-US";
      expect(t("容器 {0} 已执行「{1}」", "app", "Start")).toBe("Start completed for container app");
    } finally {
      locale.value = "zh-CN";
    }
  });
});
