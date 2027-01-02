import { parseCatalog, type AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request } from "../auth/api";
import { canUseDevEditor, createDevEditorBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "dev.editor/read";
const write = "dev.editor/write";

const app: AppManifest = {
  id: "code-studio",
  name: "代码编辑器",
  description: "面向宿主机研发工作树的多标签页代码编辑器",
  icon: "FileCode2",
  version: "1.0.0",
  entryUrl: "http://10.99.0.5:8081/packages/code-studio/1.0.0/index.html",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [write],
  devEditor: true,
  defaultSize: { width: 1380, height: 860 },
  minSize: { width: 960, height: 600 },
};

beforeEach(() => vi.resetAllMocks());

describe("devEditor shell bridge", () => {
  it("allows the combined editor through the workbench grant and checks both manifests", () => {
    const project = "dev.project/read";
    const entry = {
      ...app,
      id: "dev-workbench",
      devWorkbench: true,
      permissions: [project],
      optionalPermissions: [read, write],
    };
    const parse = (candidate: AppManifest) =>
      parseCatalog(
        { apps: [candidate] },
        {
          environment: "dev",
          catalogUrl: "https://desktop.example/catalog",
          allowedAppOrigins: ["http://10.99.0.5:8081"],
        },
        "https://desktop.example",
      );
    const combined = parse(entry)[0]!;
    expect(canUseDevEditor(combined, combined, [project], read)).toBe(true);
    expect(canUseDevEditor(combined, combined, [read, write], write)).toBe(false);
    expect(canUseDevEditor(combined, combined, [project, read], read)).toBe(true);
    expect(canUseDevEditor(combined, combined, [project, read], write)).toBe(true);
    expect(canUseDevEditor(combined, combined, [project, read, write], write)).toBe(true);
    expect(
      canUseDevEditor(combined, { ...combined, devEditor: false }, [project, read], read),
    ).toBe(false);
    for (const change of [
      { id: "code-studio" },
      { devWorkbench: false },
      { optionalPermissions: [write] },
    ])
      expect(() => parse({ ...entry, ...change })).toThrow(/读取权限/);
  });
  it("checks the devEditor capability and app grant across all 11 endpoints", async () => {
    expect(canUseDevEditor(app, app, [read], read)).toBe(true);
    expect(canUseDevEditor(app, app, [read], write)).toBe(true);
    expect(canUseDevEditor(app, app, [read, write], write)).toBe(true);
    expect(canUseDevEditor(app, { ...app, devEditor: false }, [read, write], read)).toBe(false);

    const parsedCatalog = parseCatalog(
      { apps: [app] },
      {
        environment: "dev",
        catalogUrl: "http://10.99.0.5:8080/api/identity/auth/desktop-catalog",
        allowedAppOrigins: ["http://10.99.0.5:8081"],
      },
      "http://10.99.0.5:8080",
    );
    expect(parsedCatalog[0]?.devEditor).toBe(true);

    const signal = new AbortController().signal;
    const granted = new Set<string>([read]);
    const bridge = createDevEditorBridge({
      signal,
      active: () => true,
      can: (p) => granted.has(p),
    });

    await expect(
      bridge.writeFile({
        rootPath: "/srv/mistyberry",
        relativePath: "src/app.ts",
        content: "export {};\n",
      }),
    ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });

    await expect(
      bridge.replace({
        rootPath: "/srv/mistyberry",
        query: "foo",
        replacement: "bar",
      }),
    ).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });

    vi.mocked(request).mockImplementation(async (path, options, parser) => {
      if (path === "/api/dev-agent/editor/workspaces" && options?.method === "GET") {
        return parser!(
          JSON.stringify({
            canWrite: false,
            items: [
              {
                projectId: "188000000000000101",
                projectName: "MistyBerry",
                workspaceId: "188000000000000202",
                workspaceName: "main",
                rootPath: "/srv/mistyberry",
                branch: "main",
                isPrimary: true,
              },
            ],
            total: 1,
          }),
        ) as never;
      }
      if (
        path === "/api/dev-agent/editor/inspect?rootPath=%2Fsrv%2Fmistyberry" &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            rootPath: "/srv/mistyberry",
            name: "mistyberry",
            isGitRepository: true,
            branch: "main",
            canWrite: true,
            matchedProjectId: "188000000000000101",
            matchedWorkspaceId: "188000000000000202",
          }),
        ) as never;
      }
      if (
        path === "/api/dev-agent/editor/tree?rootPath=%2Fsrv%2Fmistyberry&includeIgnored=false" &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            rootPath: "/srv/mistyberry",
            relativePath: "",
            branch: "main",
            items: [
              {
                name: "src",
                relativePath: "src",
                kind: "directory",
                sizeBytes: 0,
                updatedAt: "2026-12-20T00:00:00Z",
                gitStatus: "M",
                isIgnored: false,
                hasChildren: true,
              },
            ],
          }),
        ) as never;
      }
      if (
        path === "/api/dev-agent/editor/file?rootPath=%2Fsrv%2Fmistyberry&relativePath=src%2Fapp.ts" &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            rootPath: "/srv/mistyberry",
            relativePath: "src/app.ts",
            name: "app.ts",
            language: "typescript",
            content: "export const ready = true;\n",
            etag: "e3b0c44298fc1c14",
            lineEnding: "lf",
            sizeBytes: 27,
            isBinary: false,
            isTooLarge: false,
            readOnly: false,
            gitStatus: "M",
            updatedAt: "2026-12-20T00:01:00Z",
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/editor/file" && options?.method === "PUT") {
        return parser!(
          JSON.stringify({
            relativePath: "src/app.ts",
            etag: "next_etag_sha256",
            sizeBytes: 28,
            updatedAt: "2026-12-20T00:02:00Z",
          }),
        ) as never;
      }
      if (
        path ===
          "/api/dev-agent/editor/file-diff?rootPath=%2Fsrv%2Fmistyberry&relativePath=src%2Fapp.ts" &&
        options?.method === "GET"
      ) {
        return parser!(
          JSON.stringify({
            relativePath: "src/app.ts",
            language: "typescript",
            headExists: true,
            originalContent: "export const ready = false;\n",
            modifiedContent: "export const ready = true;\n",
            etag: "next_etag_sha256",
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/editor/entries" && options?.method === "POST") {
        return parser!(JSON.stringify({ relativePath: "src/new.ts", kind: "file" })) as never;
      }
      if (path === "/api/dev-agent/editor/entries/rename" && options?.method === "POST") {
        return parser!(JSON.stringify({ relativePath: "src/renamed.ts", kind: "file" })) as never;
      }
      if (path === "/api/dev-agent/editor/entries/delete" && options?.method === "POST") {
        return parser!(JSON.stringify({ deleted: true, relativePath: "src/renamed.ts" })) as never;
      }
      if (path === "/api/dev-agent/editor/search" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            query: "ready",
            filesMatched: 1,
            totalMatches: 1,
            truncated: false,
            durationMs: 12,
            files: [
              {
                relativePath: "src/app.ts",
                language: "typescript",
                matches: [
                  { line: 1, column: 14, matchLength: 5, lineText: "export const ready = true;" },
                ],
              },
            ],
          }),
        ) as never;
      }
      if (path === "/api/dev-agent/editor/replace" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            filesModified: 1,
            replacementsCount: 1,
            modifiedPaths: ["src/app.ts"],
          }),
        ) as never;
      }
      throw new Error(`Unexpected request: ${options?.method} ${path}`);
    });

    const workspaces = await bridge.workspaces();
    expect(workspaces.items[0]?.workspaceId).toBe("188000000000000202");

    const inspected = await bridge.inspectPath("/srv/mistyberry");
    expect(inspected.matchedProjectId).toBe("188000000000000101");

    const tree = await bridge.tree({ rootPath: "/srv/mistyberry", includeIgnored: false });
    expect(tree.items[0]?.gitStatus).toBe("M");

    const file = await bridge.readFile("/srv/mistyberry", "src/app.ts");
    expect(file.language).toBe("typescript");

    const diff = await bridge.fileDiff("/srv/mistyberry", "src/app.ts");
    expect(diff.headExists).toBe(true);

    const search = await bridge.search({ rootPath: "/srv/mistyberry", query: "ready" });
    expect(search.files[0]?.matches[0]?.line).toBe(1);

    granted.add(write);

    const written = await bridge.writeFile({
      rootPath: "/srv/mistyberry",
      relativePath: "src/app.ts",
      content: "export const ready = true;\n",
      expectedEtag: "e3b0c44298fc1c14",
    });
    expect(written.etag).toBe("next_etag_sha256");

    const created = await bridge.createEntry({
      rootPath: "/srv/mistyberry",
      relativePath: "src/new.ts",
      kind: "file",
    });
    expect(created.relativePath).toBe("src/new.ts");

    const renamed = await bridge.renameEntry({
      rootPath: "/srv/mistyberry",
      fromRelativePath: "src/new.ts",
      toRelativePath: "src/renamed.ts",
    });
    expect(renamed.relativePath).toBe("src/renamed.ts");

    const deleted = await bridge.deleteEntry({
      rootPath: "/srv/mistyberry",
      relativePath: "src/renamed.ts",
    });
    expect(deleted.deleted).toBe(true);

    const replaced = await bridge.replace({
      rootPath: "/srv/mistyberry",
      query: "ready",
      replacement: "loaded",
      relativePaths: ["src/app.ts"],
    });
    expect(replaced.replacementsCount).toBe(1);
  });
});
