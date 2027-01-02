import { expect, vi } from "vitest";
import { loadProject, type ProjectReader, type ProjectBuffer } from "../helpers/projectSources";
import type { ProjectFileLimits } from "../helpers/projectFiles";
import type { DesktopDevEditorTreeEntry } from "@mistyberry/desktop-sdk";

export const rootPath = "/demo";
export function buffer(relativePath: string, content: string): ProjectBuffer {
  return { rootPath, relativePath, content, isTooLarge: false, isBinary: false };
}
export function fixture(files: Record<string, string>) {
  const paths: string[] = [];
  const tree = vi.fn<ProjectReader["tree"]>(async ({ rootPath: root, relativePath = "" }) => {
    expect(root).toBe(rootPath);
    const prefix = relativePath ? relativePath + "/" : "";
    const children = new Map<string, DesktopDevEditorTreeEntry>();
    for (const [path, text] of Object.entries(files)) {
      if (!path.startsWith(prefix)) continue;
      const parts = path.slice(prefix.length).split("/");
      const name = parts[0]!;
      const dir = parts.length > 1;
      children.set(name, {
        name,
        relativePath: prefix + name,
        kind: dir ? "directory" : "file",
        sizeBytes: dir ? 0 : new TextEncoder().encode(text).length,
        gitStatus: null,
        updatedAt: "",
        hasChildren: dir,
        isIgnored: /^(node_modules|ignored)/.test(path),
      });
    }
    return { rootPath, relativePath, branch: "main", items: [...children.values()] };
  });
  const readFile = vi.fn<ProjectReader["readFile"]>(async (root, path) => {
    expect(root).toBe(rootPath);
    expect(Object.hasOwn(files, path)).toBe(true);
    paths.push(path);
    const content = files[path]!;
    return {
      ...buffer(path, content),
      sizeBytes: content.length,
      etag: path,
      name: path,
      language: "typescript",
      lineEnding: "lf",
      readOnly: true,
      updatedAt: "",
      gitStatus: null,
    };
  });
  const run = (
    path: string,
    content: string,
    tabs: ProjectBuffer[] = [],
    active = () => true,
    limits?: ProjectFileLimits,
  ) => loadProject({ tree, readFile }, buffer(path, content), tabs, active, limits);
  return { tree, readFile, paths, run };
}
