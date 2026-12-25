import { describe, expect, it } from "vitest";
import {
  classifyFileKind,
  formatBytes,
  formatOctal,
  formatSymbolic,
  matrixToMode,
  modeToMatrix,
  parseOctal,
} from "./format";

describe("local-files format utilities", () => {
  it("converts POSIX octal permissions round-trip", () => {
    const matrix = modeToMatrix(0o755);
    expect(matrix.owner).toEqual({ r: true, w: true, x: true });
    expect(matrix.group).toEqual({ r: true, w: false, x: true });
    expect(matrix.other).toEqual({ r: true, w: false, x: true });
    expect(matrixToMode(matrix)).toBe(0o755);
    expect(formatOctal(0o644)).toBe("0644");
    expect(formatSymbolic(0o755, "directory")).toBe("drwxr-xr-x");
    expect(formatSymbolic(0o644, "file")).toBe("-rw-r--r--");
    expect(parseOctal("0750")).toBe(0o750);
    expect(parseOctal("644")).toBe(0o644);
    expect(parseOctal("999")).toBeNull();
    expect(parseOctal("abc")).toBeNull();
  });

  it("formats byte sizes cleanly", () => {
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(1536)).toBe("1.50 KB");
    expect(formatBytes(10 * 1024 * 1024)).toBe("10.0 MB");
  });

  it("classifies file kinds by extension and exact filename", () => {
    expect(classifyFileKind("directory", "")).toBe("folder");
    expect(classifyFileKind("symlink", "")).toBe("symlink");
    expect(classifyFileKind("file", ".ts")).toBe("code");
    expect(classifyFileKind("file", ".csproj")).toBe("code");
    expect(classifyFileKind("file", ".service")).toBe("code");
    expect(classifyFileKind("file", "", "Dockerfile")).toBe("code");
    expect(classifyFileKind("file", ".env", ".env.local")).toBe("code");
    expect(classifyFileKind("file", ".log")).toBe("document");
    expect(classifyFileKind("file", "", "LICENSE")).toBe("document");
    expect(classifyFileKind("file", ".png")).toBe("image");
    expect(classifyFileKind("file", ".zip")).toBe("archive");
    expect(classifyFileKind("file", ".deb")).toBe("archive");
  });
});
