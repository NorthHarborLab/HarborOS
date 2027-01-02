import { describe, expect, it } from "vitest";
import {
  buildSolutionFolderTree,
  classifyProjectKind,
  classifySpecialFolder,
  filterProjectDirectoryEntries,
  findOwningProject,
  isSolutionItemFile,
  projectDirectoryOf,
  type ProjectDescriptor,
} from "../helpers/solutionTree";
import type { DesktopDevEditorTreeEntry } from "@mistyberry/desktop-sdk";

function makeEntry(
  partial: Partial<DesktopDevEditorTreeEntry> & { name: string; relativePath: string },
): DesktopDevEditorTreeEntry {
  return {
    kind: "file",
    sizeBytes: 100,
    updatedAt: "2026-12-25T00:00:00Z",
    gitStatus: null,
    isIgnored: false,
    hasChildren: false,
    ...partial,
  };
}

describe("solutionTree helpers (Rider-style Solution Explorer)", () => {
  it("classifies project types by SDK, OutputType, and isTestProject", () => {
    const base: ProjectDescriptor = {
      name: "App",
      relativePath: "src/App/App.csproj",
      folder: null,
      sdk: "Microsoft.NET.Sdk",
      targetFramework: "net11.0",
      outputType: "",
      isTestProject: false,
    };
    expect(classifyProjectKind(base)).toBe("library");
    expect(classifyProjectKind({ ...base, sdk: "Microsoft.NET.Sdk.Web" })).toBe("web");
    expect(classifyProjectKind({ ...base, sdk: "Microsoft.NET.Sdk.Worker" })).toBe("worker");
    expect(classifyProjectKind({ ...base, sdk: "Microsoft.NET.Sdk.Razor" })).toBe("razor");
    expect(classifyProjectKind({ ...base, outputType: "Exe" })).toBe("console");
    expect(
      classifyProjectKind({ ...base, isTestProject: true, sdk: "Microsoft.NET.Sdk.Web" }),
    ).toBe("test");
  });

  it("classifies Rider-style special folders", () => {
    expect(classifySpecialFolder("Properties")).toBe("properties");
    expect(classifySpecialFolder("Controllers")).toBe("controllers");
    expect(classifySpecialFolder("Contracts")).toBe("models");
    expect(classifySpecialFolder("Services")).toBe("services");
    expect(classifySpecialFolder("Infrastructure")).toBe("infrastructure");
    expect(classifySpecialFolder("wwwroot")).toBe("wwwroot");
    expect(classifySpecialFolder("Components")).toBe("views");
    expect(classifySpecialFolder("Common")).toBe("common");
    expect(classifySpecialFolder("Modules")).toBe("modules");
    expect(classifySpecialFolder("Configuration")).toBe("config");
    expect(classifySpecialFolder("Tests")).toBe("tests");
    expect(classifySpecialFolder("RandomFolder")).toBeNull();
  });

  it("builds nested solution folder trees from .slnx folder paths", () => {
    const projects: ProjectDescriptor[] = [
      {
        name: "MistyBerry.Workbench",
        relativePath: "src/hosts/MistyBerry.Workbench/MistyBerry.Workbench.csproj",
        folder: "src/hosts",
        sdk: "Microsoft.NET.Sdk.Web",
        targetFramework: "net11.0",
        outputType: "Exe",
        isTestProject: false,
      },
      {
        name: "MistyBerry.DevAgent",
        relativePath: "src/services/MistyBerry.DevAgent/MistyBerry.DevAgent.csproj",
        folder: "src/services",
        sdk: "Microsoft.NET.Sdk",
        targetFramework: "net11.0",
        outputType: "",
        isTestProject: false,
      },
      {
        name: "RootTool",
        relativePath: "RootTool/RootTool.csproj",
        folder: null,
        sdk: "Microsoft.NET.Sdk",
        targetFramework: "net11.0",
        outputType: "Exe",
        isTestProject: false,
      },
    ];

    const { folders, rootProjects } = buildSolutionFolderTree("MistyBerry.slnx", projects);
    expect(rootProjects.map((p) => p.name)).toEqual(["RootTool"]);
    expect(folders).toHaveLength(1);
    const srcFolder = folders[0]!;
    expect(srcFolder.name).toBe("src");
    expect(srcFolder.totalProjects).toBe(2);
    expect(srcFolder.folders.map((f) => f.name)).toEqual(["hosts", "services"]);
  });

  it("filters bin/obj/.csproj in Solution View and places Properties first", () => {
    const projPath = "src/App/App.csproj";
    const entries: DesktopDevEditorTreeEntry[] = [
      makeEntry({ name: "Program.cs", relativePath: "src/App/Program.cs" }),
      makeEntry({ name: "App.csproj", relativePath: "src/App/App.csproj" }),
      makeEntry({ name: "bin", relativePath: "src/App/bin", kind: "directory", isIgnored: true }),
      makeEntry({ name: "obj", relativePath: "src/App/obj", kind: "directory", isIgnored: true }),
      makeEntry({ name: "Controllers", relativePath: "src/App/Controllers", kind: "directory" }),
      makeEntry({ name: "Properties", relativePath: "src/App/Properties", kind: "directory" }),
    ];

    const solutionView = filterProjectDirectoryEntries(entries, projPath, false);
    expect(solutionView.map((e) => e.name)).toEqual(["Properties", "Controllers", "Program.cs"]);

    const allFilesView = filterProjectDirectoryEntries(entries, projPath, true);
    expect(allFilesView.map((e) => e.name)).toEqual([
      "Properties",
      "bin",
      "Controllers",
      "obj",
      "App.csproj",
      "Program.cs",
    ]);
  });

  it("detects solution items and locates owning project for a code file", () => {
    expect(
      isSolutionItemFile(
        makeEntry({ name: "Directory.Packages.props", relativePath: "Directory.Packages.props" }),
      ),
    ).toBe(true);
    expect(isSolutionItemFile(makeEntry({ name: "Program.cs", relativePath: "Program.cs" }))).toBe(
      false,
    );

    const projects: ProjectDescriptor[] = [
      {
        name: "MistyBerry.DevAgent",
        relativePath: "src/services/MistyBerry.DevAgent/MistyBerry.DevAgent.csproj",
        folder: "src/services",
        sdk: "Microsoft.NET.Sdk",
        targetFramework: "net11.0",
        outputType: "",
        isTestProject: false,
      },
    ];
    expect(projectDirectoryOf(projects[0]!.relativePath)).toBe("src/services/MistyBerry.DevAgent");
    expect(
      findOwningProject(projects, "src/services/MistyBerry.DevAgent/Common/DotNetSolutionService.cs")
        ?.name,
    ).toBe("MistyBerry.DevAgent");
  });
});
