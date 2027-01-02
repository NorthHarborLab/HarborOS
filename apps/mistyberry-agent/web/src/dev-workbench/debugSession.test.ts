import { describe, it, expect, vi } from "vitest";
import {
  previewDebug,
  markerCommand,
  debugSource,
  verifyDebug,
  inspectName,
  breakpoint,
  debugActions,
  type DebugReader,
} from "./helpers/debugSession";
import { pathToFileURL } from "node:url";
const root = "/work/a'b";
const path = "src/user's $(echo 1).py";
const base = {
  rootPath: root,
  relativePath: path,
  name: "main.py",
  language: "python",
  content: "pass",
  etag: "1",
  sizeBytes: 4,
  lineEnding: "lf",
  isTooLarge: false,
  isBinary: false,
  readOnly: false,
  gitStatus: null,
  updatedAt: "",
} as const;
function source() {
  const readFile = vi.fn<DebugReader["readFile"]>();
  readFile.mockResolvedValue({ ...base });
  return { readFile };
}

describe("编辑器断点", () => {
  const apply = { action: "apply", line: 2 } as const;
  const clear = { action: "clear", line: 2 } as const;
  function entry(relativePath: string) {
    const reader = source();
    reader.readFile.mockResolvedValue({ ...base, relativePath, content: "first\r\nsecond" });
    const file = { path: relativePath, etag: "1", dirty: false, lines: [2] };
    const sources = { root, active: relativePath, files: [file] };
    return { reader, file, sources };
  }
  it("切换当前文件后仍定位启动入口，移除本地标记后只允许清除已发送的行", async () => {
    const file = "目录/a'b 1.py";
    const { reader, sources } = entry(file);
    const launch = await previewDebug(reader, root, file, "", sources);
    sources.active = "more.py";
    expect(debugSource(sources, root, launch.path)?.lines).toEqual([2]);
    expect(await markerCommand(reader, root, launch, sources, apply, new Set())).toBe(
      "break " + root + "/" + file + ":2",
    );
    sources.files = [];
    await expect(markerCommand(reader, root, launch, sources, apply, new Set())).rejects.toThrow(
      "标记",
    );
    await expect(markerCommand(reader, root, launch, sources, clear, new Set())).rejects.toThrow(
      "标记",
    );
    expect(await markerCommand(reader, root, launch, sources, clear, new Set([2]))).toBe(
      "clear " + root + "/" + file + ":2",
    );
  });
  it("使用 Node 文件 URL 定位脚本，文件名不进入 JS 表达式", async () => {
    const file = '中文/a "#%)?~.mjs';
    const { reader, sources } = entry(file);
    const launch = await previewDebug(reader, root, file, "", sources);
    const url = JSON.stringify(pathToFileURL(root + "/" + file).href);
    expect(await markerCommand(reader, root, launch, sources, apply, new Set())).toBe(
      "sb(" + url + ",2)",
    );
    expect(await markerCommand(reader, root, launch, sources, clear, new Set([2]))).toBe(
      "cb(" + url + ",2)",
    );
  });
  it.each(["test;;quit.py", "file,condition.py"])(
    "不向 pdb 发送命令或条件分隔符 %s",
    async (file) => {
      const { reader, sources } = entry(file);
      const launch = await previewDebug(reader, root, file, "", sources);
      await expect(markerCommand(reader, root, launch, sources, apply, new Set())).rejects.toThrow(
        "pdb",
      );
      await expect(
        markerCommand(reader, root, launch, sources, clear, new Set([2])),
      ).rejects.toThrow("pdb");
    },
  );
  it("标记复核拒绝工作区切换、未保存内容、编辑器过期、磁盘过期与权限撤销", async () => {
    const { reader, sources, file } = entry(path);
    const launch = await previewDebug(reader, root, path, "", sources);
    expect(debugSource(sources, "/other", path)).toBeUndefined();
    await expect(verifyDebug(reader, "/other", launch, sources)).rejects.toThrow("工作区");
    await expect(
      markerCommand(reader, root, launch, { ...sources, root: "/other" }, clear, new Set([2])),
    ).rejects.toThrow("工作区");
    file.dirty = true;
    await expect(verifyDebug(reader, root, launch, sources)).rejects.toThrow("版本");
    file.dirty = false;
    file.etag = "2";
    await expect(previewDebug(reader, root, path, "", sources)).rejects.toThrow("版本");
    await expect(markerCommand(reader, root, launch, sources, apply, new Set())).rejects.toThrow(
      "版本",
    );
    file.etag = "1";
    reader.readFile.mockResolvedValueOnce({ ...base, etag: "2" });
    await expect(markerCommand(reader, root, launch, sources, apply, new Set())).rejects.toThrow(
      "变化",
    );
    reader.readFile.mockRejectedValueOnce(Error("撤权"));
    await expect(markerCommand(reader, root, launch, sources, clear, new Set([2]))).rejects.toThrow(
      "撤权",
    );
  });
  it("拦截无效标记和超出文件的行号", async () => {
    const { reader, sources, file } = entry(path);
    const launch = await previewDebug(reader, root, path, "", sources);
    for (const line of [0, -1, 1.5, 1e7, 3]) {
      file.lines = [line];
      await expect(
        markerCommand(reader, root, launch, sources, { ...apply, line }, new Set()),
      ).rejects.toThrow("行号");
    }
  });
});
describe("终端调试", () => {
  it("入口、工作区和可执行路径单独转义，Python 在隔离模式启动", async () => {
    const reader = source();
    const launch = await previewDebug(reader, root, path, "/bin/a'b");
    expect(reader.readFile).toHaveBeenCalledWith(root, path);
    expect(launch.line).toContain('exec "$3" -I -m pdb "$file"');
    expect(launch.line).toContain(
      "debug '/work/a'\\''b' 'src/user'\\''s $(echo 1).py' '/bin/a'\\''b'",
    );
    expect(launch.line.startsWith("exec /bin/sh ")).toBe(true);
    expect(launch.line).toContain("/usr/bin/realpath");
  });
  it.each(["a.js", "a.mjs", "a.cjs", "a.ts", "a.mts", "a.cts"])(
    "Node 使用随机端口 %s",
    async (relativePath) => {
      const reader = source();
      reader.readFile.mockResolvedValue({ ...base, relativePath });
      const launch = await previewDebug(reader, root, relativePath, "");
      expect(launch.engine).toBe("node");
      expect(launch.line).toContain('inspect --port=0 "$file"');
      expect(launch.line).toContain("unset NODE_OPTIONS");
    },
  );
  it("在读取前拦截无效路径和命令", async () => {
    const reader = source();
    for (const value of [
      "a.d.ts",
      "a.d.mts",
      "a.d.cts",
      "a.tsx",
      "/a.py",
      "./a.py",
      "a/../b.py",
      "a//b.py",
      "evil\nx.py",
      "a\u202e.py",
      ".git/a.js",
      "a\\x.py",
      "字".repeat(1000) + ".py",
    ]) {
      await expect(previewDebug(reader, root, value, "")).rejects.toThrow();
    }
    for (const value of ["node", "/bin/node\r", "/tmp/\x1b"]) {
      await expect(previewDebug(reader, root, path, value)).rejects.toThrow();
    }
    expect(reader.readFile).not.toHaveBeenCalled();
  });
  it("确认时重新核对入口的路径、版本和可读状态", async () => {
    const reader = source();
    const launch = await previewDebug(reader, root, path, "");
    await verifyDebug(reader, root, launch);
    for (const change of [
      { rootPath: "/other" },
      { relativePath: "other.py" },
      { etag: "2" },
      { etag: "" },
      { isBinary: true },
      { isTooLarge: true },
    ]) {
      reader.readFile.mockResolvedValueOnce({ ...base, ...change });
      await expect(verifyDebug(reader, root, launch)).rejects.toThrow();
    }
    reader.readFile.mockRejectedValueOnce(Error("撤权"));
    await expect(verifyDebug(reader, root, launch)).rejects.toThrow("撤权");
  });
  it("快捷操作仅接受行号和单一变量名", () => {
    expect(breakpoint("pdb", "4")).toBe("break 4");
    expect(breakpoint("node", "4")).toBe("sb(4)");
    expect(inspectName("pdb", "值_1")).toBe("p 值_1");
    expect(inspectName("node", "$name")).toBe("p $name");
    for (const value of [
      "-1",
      "1\n",
      "0",
      "1.2",
      "3;quit",
      "x()",
      "$()",
      "a.b",
      "a b",
      "a\rnext",
    ]) {
      expect(breakpoint("pdb", value)).toBe("");
      expect(inspectName("node", value)).toBe("");
    }
  });
});

describe("本地 GDB 调试", () => {
  const program = "build/my app";
  function native(file = "src/计算 1.cpp", rootPath = root) {
    const reader = source();
    const src = { ...base, relativePath: file, rootPath, content: "int main() {\nreturn 0;\n}" };
    const executable = {
      ...base,
      relativePath: program,
      rootPath,
      isBinary: true,
      content: "",
      etag: "bin1",
    };
    reader.readFile.mockImplementation(async (_, p) => (p === file ? src : executable));
    const sources = {
      root: rootPath,
      active: file,
      files: [{ path: file, dirty: false, etag: src.etag, lines: [2] }],
    };
    return { reader, sources, src, executable };
  }
  it.each([".c", ".cpp", ".cc", ".cxx", ".C", ".c++"])(
    "仅加载本地符号，启动前复核源文件和可执行程序 %s",
    async (ext) => {
      const { reader, sources } = native("src/计算 1" + ext);
      const launch = await previewDebug(reader, root, sources.active, "", sources, program);
      expect(launch.engine).toBe("gdb");
      expect(launch.executable).toEqual({ path: program, etag: "bin1" });
      expect(launch.line).toContain("'/usr/bin/gdb' 'build/my app'");
      for (const item of [
        'test -x "$program"',
        'realpath -e -- "$program"',
        'DEBUGINFOD_URLS=""',
        "--nx",
        "set auto-load off",
        "set debuginfod enabled off",
        "set startup-with-shell off",
        "set breakpoint pending off",
        '--se="$program"',
      ])
        expect(launch.line).toContain(item);
      expect(launch.line).not.toMatch(/-ex\s|--args|\b(?:start|run|gcc)\b/u);
      await verifyDebug(reader, root, launch, sources);
      expect(reader.readFile.mock.calls).toEqual([
        [root, sources.active],
        [root, program],
        [root, sources.active],
        [root, program],
      ]);
    },
  );
  it("拒绝非工作区二进制及版本变化，撤权后停止生成断点命令", async () => {
    const { reader, sources, src, executable } = native();
    const init = () => previewDebug(reader, root, sources.active, "", sources, program);
    for (const invalid of [
      { etag: "" },
      { rootPath: "/other" },
      { relativePath: "unknown" },
      { isBinary: false },
      { isTooLarge: true },
    ]) {
      reader.readFile
        .mockResolvedValueOnce(src)
        .mockResolvedValueOnce({ ...executable, ...invalid });
      await expect(init()).rejects.toThrow("二进制");
    }
    const launch = await init();
    executable.etag = "new";
    await expect(verifyDebug(reader, root, launch, sources)).rejects.toThrow("可执行文件已变化");
    await expect(
      markerCommand(reader, root, launch, sources, { action: "apply", line: 2 }, new Set()),
    ).rejects.toThrow("可执行文件已变化");
    reader.readFile.mockResolvedValueOnce(src).mockRejectedValueOnce(Error("撤权"));
    await expect(
      markerCommand(reader, root, launch, sources, { action: "clear", line: 2 }, new Set([2])),
    ).rejects.toThrow("撤权");
  });
  it("拒绝绝对路径、目录穿越、控制字符及混用源文件", async () => {
    const { reader, sources } = native();
    for (const bad of [
      "",
      "/bin/echo",
      "../file",
      "foo//bar",
      ".git/hooks/pre",
      "prog\nrun",
      sources.active,
    ]) {
      await expect(previewDebug(reader, root, sources.active, "", sources, bad)).rejects.toThrow();
    }
    expect(reader.readFile).not.toHaveBeenCalled();
  });
  it("在 GDB 提示符下精确指定入口和行号，不发送条件表达式", async () => {
    for (const folder of [root, "/tmp/计算 if 结果"]) {
      const { reader, sources } = native("src/来源 1.c", folder);
      const launch = await previewDebug(reader, folder, sources.active, "", sources, program);
      const location =
        folder === root ? root + "/src/来源 1.c:2" : "'/tmp/计算 if 结果/src/来源 1.c':2";
      expect(
        await markerCommand(
          reader,
          folder,
          launch,
          sources,
          { action: "apply", line: 2 },
          new Set(),
        ),
      ).toBe("break " + location);
      expect(
        await markerCommand(
          reader,
          folder,
          launch,
          sources,
          { action: "clear", line: 2 },
          new Set([2]),
        ),
      ).toBe("clear " + location);
    }
    for (const file of ["src/test if cond.c", 'src/".c', "src/part:1.c"]) {
      const { reader, sources } = native(file);
      const launch = await previewDebug(reader, root, file, "", sources, program);
      await expect(
        markerCommand(reader, root, launch, sources, { action: "apply", line: 2 }, new Set()),
      ).rejects.toThrow("安全定位");
    }
    expect(debugActions.map((item) => item.gdb)).toEqual([
      "continue",
      "next",
      "step",
      "finish",
      "backtrace",
      "info breakpoints",
      "quit",
    ]);
    expect(inspectName("gdb", "total")).toBe("print total");
    expect(inspectName("gdb", "call()")).toBe("");
    expect(inspectName("gdb", "val\nquit")).toBe("");
  });
});
