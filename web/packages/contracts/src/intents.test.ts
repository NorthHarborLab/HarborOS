import { describe, expect, it } from "vitest";
import { encodeAppIntent, parseAppIntent, type DesktopAppIntent } from "./intents";

describe("DesktopAppIntent lossless codec", () => {
  it("round-trips all cross-app intents without undefined open-param fields", () => {
    const intents: DesktopAppIntent[] = [
      { intent: "open-proxy-port", upstreamPort: 3000, suggestedDomain: "site.test" },
      { intent: "open-service-logs", unitName: "nginx", search: "error" },
      { intent: "open-service-logs" },
      { intent: "open-workspace", rootPath: "/srv/harbor" },
      {
        intent: "open-workspace",
        rootPath: "/srv/harbor",
        filePath: "src/Program.cs",
        line: 42,
        column: 8,
      },
      { intent: "open-local-cwd", cwd: "/home/hope/development/HarborWorkbench" },
      { intent: "open-remote-host", hostId: "188000000000000101" },
      { intent: "open-project-path", rootPath: "/home/hope/development/HarborWorkbench" },
      { intent: "reveal-path", path: "/var/log/syslog" },
      { intent: "focus-port", port: 5173, pid: 1024 },
      { intent: "focus-port", port: 3000 },
      { intent: "focus-port", pid: 4096 },
      { intent: "preview-port", port: 5173 },
      { intent: "preview-port", port: 5173, path: "/dashboard" },
      { intent: "prefill-firewall-port", port: 8443, protocol: "tcp" },
      { intent: "prefill-firewall-port", port: 51820, protocol: "udp" },
      { intent: "open-sqlite-file", filePath: "/var/lib/app/data.db" },
      { intent: "debug-http-endpoint", baseUrl: "http://127.0.0.1:5000/api" },
      { intent: "open-remote-files" },
      { intent: "open-remote-files", hostId: "188000000000000101" },
      {
        intent: "open-remote-files",
        hostId: "188000000000000101",
        remotePath: "/var/www",
        localPath: "/home/hope/Downloads",
      },
      { intent: "open-remote-files", localPath: "/srv/releases" },
    ];
    expect(new Set(intents.map((item) => item.intent)).size).toBe(13);

    for (const item of intents) {
      const encoded = encodeAppIntent(item);
      expect(Object.values(encoded)).not.toContain(undefined);
      expect(parseAppIntent(encoded)).toEqual(item);
    }
  });

  it("returns null for empty, unknown or malformed open parameters", () => {
    expect(parseAppIntent()).toBeNull();
    expect(parseAppIntent({ intent: "open-proxy-port", upstreamPort: 65536 })).toBeNull();
    expect(parseAppIntent({ intent: "open-service-logs", search: "a\nb" })).toBeNull();
    expect(parseAppIntent(null)).toBeNull();
    expect(parseAppIntent({})).toBeNull();
    expect(parseAppIntent({ notificationId: "123" })).toBeNull();
    expect(parseAppIntent({ intent: "unknown-intent" })).toBeNull();
    expect(parseAppIntent({ intent: "open-workspace", rootPath: "   " })).toBeNull();
    expect(parseAppIntent({ intent: "open-workspace", rootPath: "/srv/a", line: 0 })).toBeNull();
    expect(parseAppIntent({ intent: "preview-port", port: 70000 })).toBeNull();
    expect(
      parseAppIntent({ intent: "prefill-firewall-port", port: 80, protocol: "icmp" }),
    ).toBeNull();
    expect(parseAppIntent({ intent: "open-remote-files", hostId: "bad\nid" })).toBeNull();
    expect(parseAppIntent({ intent: "open-remote-files", remotePath: 42 })).toBeNull();
    expect(
      parseAppIntent({ intent: "open-remote-files", hostId: "", remotePath: " /tmp " }),
    ).toEqual({ intent: "open-remote-files", remotePath: "/tmp" });
  });

  it("rejects invalid intent arguments during encoding", () => {
    expect(() => encodeAppIntent({ intent: "open-local-cwd", cwd: "   " })).toThrow();
    expect(() => encodeAppIntent({ intent: "open-local-cwd", cwd: "/tmp/bad\nline" })).toThrow();
    expect(() => encodeAppIntent({ intent: "open-remote-files", hostId: "  " })).toThrow();
    expect(() =>
      encodeAppIntent({ intent: "open-remote-files", remotePath: "/tmp/a\0b" }),
    ).toThrow();
    expect(() => encodeAppIntent({ intent: "preview-port", port: 0 })).toThrow();
    expect(() => encodeAppIntent({ intent: "preview-port", port: 65536 })).toThrow();
    expect(() =>
      encodeAppIntent({
        intent: "prefill-firewall-port",
        port: 443,
        protocol: "icmp" as "tcp",
      }),
    ).toThrow();
  });
});
