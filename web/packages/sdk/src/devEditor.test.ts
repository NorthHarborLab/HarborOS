import type { DesktopDevEditor } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { createDevEditorClient, dispatchDevEditor } from "./devEditor";

function service(): DesktopDevEditor {
  return {
    workspaces: vi.fn(),
    inspectPath: vi.fn(),
    tree: vi.fn(),
    readFile: vi.fn(),
    writeFile: vi.fn(),
    fileDiff: vi.fn(),
    createEntry: vi.fn(),
    renameEntry: vi.fn(),
    deleteEntry: vi.fn(),
    uploadFile: vi.fn(),
    copyFromHost: vi.fn(),
    search: vi.fn(),
    replace: vi.fn(),
    inspectSolution: vi.fn(),
    buildSolution: vi.fn(),
    testSolution: vi.fn(),
    manageSolutionPackage: vi.fn(),
    manageSolutionReference: vi.fn(),
    listLspServers: vi.fn(),
    createLspTicket: vi.fn(),
    listDapAdapters: vi.fn(),
    createDapTicket: vi.fn(),
  };
}

describe("devEditor iframe protocol", () => {
  it("forwards all 11 typed workspace, tree, file, diff, entry and search/replace operations", async () => {
    const capability = service();
    const client = createDevEditorClient(
      async (method, params) => (await dispatchDevEditor(method, params, capability)) as never,
    );

    await client.workspaces();
    expect(capability.workspaces).toHaveBeenCalledOnce();

    await client.inspectPath("/srv/mistyberry");
    expect(capability.inspectPath).toHaveBeenCalledExactlyOnceWith("/srv/mistyberry");

    await client.tree({ rootPath: "/srv/mistyberry", relativePath: "src", includeIgnored: false });
    expect(capability.tree).toHaveBeenCalledExactlyOnceWith({
      rootPath: "/srv/mistyberry",
      relativePath: "src",
      includeIgnored: false,
    });

    await client.readFile("/srv/mistyberry", "src/main.ts");
    expect(capability.readFile).toHaveBeenCalledExactlyOnceWith("/srv/mistyberry", "src/main.ts");

    await client.writeFile({
      rootPath: "/srv/mistyberry",
      relativePath: "src/main.ts",
      content: "  const x = 1;\n",
      expectedEtag: "abc123",
      lineEnding: "lf",
    });
    expect(capability.writeFile).toHaveBeenCalledExactlyOnceWith({
      rootPath: "/srv/mistyberry",
      relativePath: "src/main.ts",
      content: "  const x = 1;\n",
      expectedEtag: "abc123",
      lineEnding: "lf",
    });

    await client.fileDiff("/srv/mistyberry", "src/main.ts");
    expect(capability.fileDiff).toHaveBeenCalledExactlyOnceWith("/srv/mistyberry", "src/main.ts");

    await client.createEntry({
      rootPath: "/srv/mistyberry",
      relativePath: "src/new.ts",
      kind: "file",
      initialContent: "",
    });
    await client.renameEntry({
      rootPath: "/srv/mistyberry",
      fromRelativePath: "src/new.ts",
      toRelativePath: "src/renamed.ts",
    });
    await client.deleteEntry({
      rootPath: "/srv/mistyberry",
      relativePath: "src/renamed.ts",
    });

    await client.search({
      rootPath: "/srv/mistyberry",
      query: " createDesktopClient ",
      caseSensitive: true,
      maxResults: 200,
    });
    expect(capability.search).toHaveBeenCalledExactlyOnceWith({
      rootPath: "/srv/mistyberry",
      query: " createDesktopClient ",
      caseSensitive: true,
      maxResults: 200,
    });

    await client.replace({
      rootPath: "/srv/mistyberry",
      query: "oldName",
      replacement: "",
      relativePaths: ["src/main.ts"],
    });
    expect(capability.replace).toHaveBeenCalledExactlyOnceWith({
      rootPath: "/srv/mistyberry",
      query: "oldName",
      replacement: "",
      relativePaths: ["src/main.ts"],
    });
  });

  it("rejects relative root paths, path traversal, .git deletion and malformed queries", async () => {
    const capability = service();
    for (const [method, params] of [
      ["devEditor.inspectPath", { rootPath: "relative/root" }],
      ["devEditor.readFile", { rootPath: "/srv/mistyberry", relativePath: "../etc/passwd" }],
      ["devEditor.readFile", { rootPath: "/srv/mistyberry", relativePath: "/absolute/file.ts" }],
      ["devEditor.deleteEntry", { input: { rootPath: "/srv/mistyberry", relativePath: ".git" } }],
      [
        "devEditor.writeFile",
        {
          input: {
            rootPath: "/srv/mistyberry",
            relativePath: "a.ts",
            content: "ok",
            lineEnding: "cr",
          },
        },
      ],
      ["devEditor.search", { input: { rootPath: "/srv/mistyberry", query: "" } }],
    ] as const) {
      await expect(dispatchDevEditor(method as never, params, capability)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
        status: 400,
      });
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when devEditor capability is not bound", async () => {
    await expect(dispatchDevEditor("devEditor.workspaces", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
