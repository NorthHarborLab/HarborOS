import { zipSync, strToU8 } from "fflate";
import { describe, expect, it, vi } from "vitest";
import { FolderTree } from "lucide-vue-next";

const mockRequest = vi.hoisted(() => vi.fn());
vi.mock("@harbor/desktop-sdk", async (importOriginal) => {
  const actual = await importOriginal<Record<string, unknown>>();
  return {
    ...actual,
    createDesktopClient: () => ({
      appBackend: {
        request: mockRequest,
        createStreamTicket: vi.fn(),
      },
      intents: { onReceive: () => () => undefined },
      onWindowOpened: () => () => undefined,
      ready: vi.fn(),
    }),
  };
});

import { createCodeStudioHostClient } from "../../codeBackendClient";
import {
  extractDebugExpressionAtPosition,
  formatDebugHoverMarkdown,
} from "../../editor/helpers/monacoDebugBridge";
import {
  buildRiderTheme,
  buildVsCodeDarkTheme,
  readHostSemanticPalette,
  type HostSemanticPalette,
} from "../../editor/helpers/monacoTheme";
import {
  defaultEditorTypography,
  editorThemeChoice,
  resetFallbackLayoutStorage,
  seedFallbackLayoutStorage,
  useWorkspace,
  type WorkspaceView,
} from "../../editor/workspace/layout";
import { languagePacks } from "../../editor/extensions/languagePacks";
import { parseVsix } from "../../editor/extensions/vsix";

const samplePalette: HostSemanticPalette = {
  mode: "dark",
  surface: { r: 30, g: 31, b: 34, a: 1 },
  surfaceMuted: { r: 38, g: 40, b: 44, a: 1 },
  surfaceElevated: { r: 43, g: 45, b: 48, a: 1 },
  surfaceSubtle: { r: 53, g: 55, b: 60, a: 1 },
  text: { r: 188, g: 190, b: 196, a: 1 },
  textStrong: { r: 223, g: 225, b: 229, a: 1 },
  textMuted: { r: 122, g: 126, b: 133, a: 1 },
  textSubtle: { r: 100, g: 104, b: 112, a: 1 },
  border: { r: 67, g: 69, b: 74, a: 1 },
  borderStrong: { r: 90, g: 93, b: 99, a: 1 },
  accent: { r: 74, g: 136, b: 199, a: 1 },
  onAccent: { r: 255, g: 255, b: 255, a: 1 },
  danger: { r: 247, g: 84, b: 100, a: 1 },
  success: { r: 106, g: 171, b: 115, a: 1 },
  warning: { r: 207, g: 142, b: 109, a: 1 },
};

describe("Harbor Code v1.1.0 overhaul helpers", () => {
  it("extracts chained debug expressions and formats hover markdown", () => {
    const line = "  const total = order.items.count + tax;";
    expect(extractDebugExpressionAtPosition(line, 23)).toBe("order.items");
    expect(extractDebugExpressionAtPosition(line, 31)).toBe("order.items.count");
    expect(extractDebugExpressionAtPosition("return counter + 1;", 10)).toBe("counter");

    const markdown = formatDebugHoverMarkdown("counter", "42", "int", [
      { name: "hex", value: "0x2a", type: "string", variablesReference: 0 },
    ]);
    expect(markdown).toContain("counter = {int} 42");
    expect(markdown).toContain("hex = {string} 0x2a");
  });

  it("builds Rider Dark, Rider Light, and VS Code Dark+ themes with rich rules", () => {
    const riderDark = buildRiderTheme("dark", samplePalette);
    const riderLight = buildRiderTheme("light", { ...samplePalette, mode: "light" });
    const vscodeDark = buildVsCodeDarkTheme(samplePalette);

    expect(riderDark.base).toBe("vs-dark");
    expect(riderLight.base).toBe("vs");
    expect(vscodeDark.base).toBe("vs-dark");
    expect(riderDark.rules.length).toBeGreaterThan(10);
    expect(riderLight.rules.length).toBeGreaterThan(10);
    expect(vscodeDark.rules.length).toBeGreaterThan(10);
    expect(typeof readHostSemanticPalette).toBe("function");
  });

  it("migrates legacy solution dock tab to merged explorer and preserves typography preferences", () => {
    resetFallbackLayoutStorage();
    const views: WorkspaceView[] = [
      { id: "explorer", label: "文件", icon: FolderTree, edge: "left", initial: true },
      { id: "search", label: "搜索", icon: FolderTree, edge: "left" },
      { id: "services", label: "服务", icon: FolderTree, edge: "bottom", initial: true },
    ];
    seedFallbackLayoutStorage(
      "harbor.workspace.overhaul-test.v1",
      JSON.stringify({
        editor: {
          fontFamily: "JetBrains Mono",
          fontSize: 15,
          lineHeight: 24,
          fontLigatures: false,
          wordWrap: "on",
          minimap: true,
          colorScheme: "vscode-dark",
        },
        order: ["solution", "search", "services"],
        views: {
          solution: { enabled: true, edge: "left" },
          explorer: { enabled: false, edge: "right" },
          search: { enabled: true, edge: "left" },
          services: { enabled: true, edge: "bottom" },
        },
        active: { left: "solution", right: "", bottom: "services" },
        sizes: { left: 320, right: 360, bottom: 280 },
      }),
    );

    const state = useWorkspace("overhaul-test", views);
    expect(state.layout.value.active.left).toBe("explorer");
    expect(state.layout.value.views.explorer).toEqual({ enabled: true, edge: "left" });
    expect(state.layout.value.editor).toEqual({
      ...defaultEditorTypography,
      fontFamily: "JetBrains Mono",
      fontSize: 15,
      lineHeight: 24,
      fontLigatures: false,
      wordWrap: "on",
      minimap: true,
      colorScheme: "vscode-dark",
    });
    expect(editorThemeChoice("rider-dark")).toEqual({
      colorScheme: "rider-dark",
      extensionThemeId: undefined,
    });
    expect(editorThemeChoice("acme.theme")).toEqual({
      colorScheme: "extension",
      extensionThemeId: "acme.theme",
    });
  });

  it("exposes built-in language packs and extracts contributes.debuggers from VSIX", () => {
    expect(languagePacks.length).toBeGreaterThanOrEqual(8);
    expect(languagePacks.some((pack) => pack.adapterId === "netcoredbg")).toBe(true);
    expect(languagePacks.some((pack) => pack.adapterId === "node-inspector")).toBe(true);

    const manifest = {
      publisher: "acme",
      name: "demo-debug",
      displayName: "Demo Debug",
      version: "1.0.0",
      contributes: {
        debuggers: [
          {
            type: "demo-dap",
            label: "Demo DAP",
            languages: ["csharp", "typescript"],
            program: "./out/adapter.js",
            runtime: "node",
          },
        ],
      },
    };
    const bytes = zipSync({
      "extension/package.json": strToU8(JSON.stringify(manifest)),
    });
    const parsed = parseVsix(bytes, "acme.demo-debug");
    const debuggers = parsed.debuggers ?? [];
    expect(debuggers).toHaveLength(1);
    expect(debuggers[0]).toEqual({
      type: "demo-dap",
      label: "Demo DAP",
      languages: ["csharp", "typescript"],
      program: "./out/adapter.js",
      runtime: "node",
    });
  });

  it("unwraps /projects CodeWorkspaceListDto wrapper into DesktopDevProject[]", async () => {
    mockRequest.mockResolvedValueOnce({
      status: 200,
      bodyText: JSON.stringify({
        enabled: true,
        items: [
          {
            id: "ws-1",
            name: "HarborOS",
            projectId: "proj-1",
            projectName: "HarborOS",
            rootPath: "/home/hope/development/HarborOS",
          },
        ],
        total: 1,
      }),
    });
    const client = createCodeStudioHostClient();
    const projects = await client.devWorkbench.projects();
    expect(Array.isArray(projects)).toBe(true);
    expect(projects.find((p) => p.id === "proj-1")?.name).toBe("HarborOS");
  });
});
