import { encodeAppIntent, openAppIntent, type DesktopOpenParams } from "@mistyberry/desktop-sdk";
import { describe, expect, it } from "vitest";
import {
  ancestorDirectoriesOf,
  normalizeFilePathWithinRoot,
  normalizeRelativeEntryPath,
  resolveOpenWorkspaceIntent,
  validateInspectRootInput,
} from "../../editor/helpers/pathAndIntent";

describe("code-studio path normalization and cross-app open-workspace intent", () => {
  it("parses open-workspace intent with relative filePath, line and column", () => {
    const params = encodeAppIntent({
      intent: "open-workspace",
      rootPath: "/srv/projects/mistyberry/",
      filePath: "./src/core/engine.ts",
      line: 42,
      column: 9,
    });

    const resolved = resolveOpenWorkspaceIntent(params);
    expect(resolved).toEqual({
      rootPath: "/srv/projects/mistyberry",
      relativePath: "src/core/engine.ts",
      line: 42,
      column: 9,
    });
  });

  it("normalizes an absolute filePath located under rootPath into a workspace-relative path", () => {
    const params = encodeAppIntent({
      intent: "open-workspace",
      rootPath: "/srv/projects/mistyberry",
      filePath: "/srv/projects/mistyberry/packages/app/main.ts",
      line: 15,
    });

    const resolved = resolveOpenWorkspaceIntent(params);
    expect(resolved).toEqual({
      rootPath: "/srv/projects/mistyberry",
      relativePath: "packages/app/main.ts",
      line: 15,
    });
  });

  it("rejects absolute paths outside rootPath and traversal or .git paths without losing rootPath", () => {
    const outsideParams = encodeAppIntent({
      intent: "open-workspace",
      rootPath: "/srv/projects/mistyberry",
      filePath: "/etc/hosts",
    });
    const outsideResolved = resolveOpenWorkspaceIntent(outsideParams);
    expect(outsideResolved?.rootPath).toBe("/srv/projects/mistyberry");
    expect(outsideResolved?.relativePath).toBeUndefined();
    expect(outsideResolved?.rejectedFilePathReason).toContain("不在当前工作区目录下");

    expect(normalizeFilePathWithinRoot("/srv/projects/mistyberry", "../outside.ts").ok).toBe(false);
    expect(normalizeRelativeEntryPath(".git/config").ok).toBe(false);
  });

  it("ignores unrelated intents or invalid rootPath payloads", () => {
    const portParams = encodeAppIntent({ intent: "focus-port", port: 8080 });
    expect(resolveOpenWorkspaceIntent(portParams)).toBeNull();
    expect(resolveOpenWorkspaceIntent(null)).toBeNull();
    expect(resolveOpenWorkspaceIntent({ intent: "open-workspace", rootPath: "/" })).toBeNull();
  });

  it("validates inspectPath root input and computes ancestor directories", () => {
    expect(validateInspectRootInput("")).toBeTruthy();
    expect(validateInspectRootInput("relative/dir")).toBeTruthy();
    expect(validateInspectRootInput("/")).toBeTruthy();
    expect(validateInspectRootInput("/srv/../etc")).toBeTruthy();
    expect(validateInspectRootInput("/srv/workspace/demo")).toBeNull();

    expect(ancestorDirectoriesOf("src/components/editor/Pane.vue")).toEqual([
      "src",
      "src/components",
      "src/components/editor",
    ]);
    expect(ancestorDirectoriesOf("README.md")).toEqual([]);
  });

  it("dispatches outgoing cross-app intents to host-terminal, dev-workbench and host-ports", async () => {
    const calls: Array<{ appId: string; params?: DesktopOpenParams }> = [];
    const mockClient = {
      window: {
        async open(appId: string, params?: DesktopOpenParams) {
          calls.push({ appId, params });
        },
      },
    };

    await openAppIntent(mockClient, "host-terminal", {
      intent: "open-local-cwd",
      cwd: "/srv/workspace/demo",
    });
    await openAppIntent(mockClient, "dev-workbench", {
      intent: "open-project-path",
      rootPath: "/srv/workspace/demo",
    });
    await mockClient.window.open("host-ports", encodeAppIntent({ intent: "focus-port" }));

    expect(calls).toEqual([
      {
        appId: "host-terminal",
        params: { intent: "open-local-cwd", cwd: "/srv/workspace/demo" },
      },
      {
        appId: "dev-workbench",
        params: { intent: "open-project-path", rootPath: "/srv/workspace/demo" },
      },
      {
        appId: "host-ports",
        params: { intent: "focus-port" },
      },
    ]);
  });
});
