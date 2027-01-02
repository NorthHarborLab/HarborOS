import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type * as Monaco from "monaco-editor";
import { buffer, fixture } from "./projectFixture";

const FakeWorker = vi.hoisted(() => {
  class MockWorker {
    static instances: MockWorker[] = [];
    onmessage: ((event: MessageEvent) => void) | null = null;
    onerror: (() => void) | null = null;
    onmessageerror: (() => void) | null = null;
    posted: unknown[] = [];
    terminated = false;

    constructor() {
      MockWorker.instances.push(this);
    }

    postMessage(data: unknown) {
      this.posted.push(data);
    }

    terminate() {
      this.terminated = true;
    }

    emit(data: unknown) {
      this.onmessage?.({ data } as MessageEvent);
    }
  }
  return MockWorker;
});

vi.mock("../helpers/csharp.worker?worker", () => ({
  default: FakeWorker,
}));

vi.mock("../helpers/monacoSetup", () => ({
  setScriptChecking: vi.fn(),
}));

import { bindCSharpProject, resetCSharpWorkerForTests } from "../helpers/csharpChecking";

function fakeMonaco() {
  const markers: unknown[] = [];
  const disposable = () => ({ dispose: vi.fn() });
  const api = {
    MarkerSeverity: { Error: 8, Warning: 4 },
    Uri: {
      from: ({ path }: { path: string }) => ({ toString: () => "inmemory://mistyberry-editor" + path }),
    },
    Range: class {
      constructor(
        public startLineNumber: number,
        public startColumn: number,
        public endLineNumber: number,
        public endColumn: number,
      ) {}
    },
    editor: {
      setModelMarkers: vi.fn((_m: unknown, _owner: string, items: unknown[]) => {
        markers.push(items);
      }),
      getModel: vi.fn(() => null),
      createModel: vi.fn(() => ({ isDisposed: () => false, dispose: vi.fn() })),
      registerEditorOpener: vi.fn(disposable),
    },
    languages: {
      CompletionItemKind: {
        Method: 1,
        Function: 2,
        Constructor: 3,
        Field: 4,
        Variable: 5,
        Class: 6,
        Interface: 7,
        Module: 8,
        Property: 9,
        Enum: 10,
        Keyword: 11,
        Constant: 12,
        Text: 13,
      },
      registerCompletionItemProvider: vi.fn(disposable),
      registerHoverProvider: vi.fn(disposable),
      registerDefinitionProvider: vi.fn(disposable),
    },
  } as unknown as typeof Monaco;
  return { api, markers };
}

function fakeModel(text: string) {
  let version = 1;
  return {
    getValue: () => text,
    getVersionId: () => version,
    isDisposed: () => false,
    onDidChangeContent: () => ({ dispose: vi.fn() }),
    onWillDispose: () => ({ dispose: vi.fn() }),
    bump: () => {
      version++;
    },
  } as unknown as Monaco.editor.ITextModel & { bump(): void };
}

describe("bindCSharpProject", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    FakeWorker.instances = [];
    resetCSharpWorkerForTests();
  });

  afterEach(() => {
    resetCSharpWorkerForTests();
    vi.useRealTimers();
  });

  it("keeps cold Roslyn download alive past 25s while progress advances", async () => {
    const fs = fixture({
      "app/App.csproj": '<Project Sdk="Microsoft.NET.Sdk"></Project>',
      "app/Program.cs": "class Program {}",
    });
    const { api } = fakeMonaco();
    const model = fakeModel("class Program {}");
    const states: { label: string; detail: string }[] = [];
    const fail = vi.fn();

    const binding = bindCSharpProject(api, model, {
      reader: fs,
      entry: buffer("app/Program.cs", "class Program {}"),
      tabs: () => [],
      valid: () => true,
      state: (s) => states.push(s),
      open: vi.fn(),
      fail,
    });

    await vi.advanceTimersByTimeAsync(100);
    expect(FakeWorker.instances).toHaveLength(1);
    const worker = FakeWorker.instances[0]!;
    expect(worker.posted[0]).toEqual({ kind: "warmup" });
    const initMsg = worker.posted.find(
      (m): m is { id: number; kind: string } =>
        typeof m === "object" && m !== null && (m as { kind?: string }).kind === "initialize",
    );
    expect(initMsg).toBeDefined();

    // 模拟慢速网络持续 60 秒下载，期间持续回报资源进度，不应在 25 秒误判失败。
    for (let step = 1; step <= 4; step++) {
      await vi.advanceTimersByTimeAsync(15_000);
      worker.emit({ type: "progress", loaded: step * 40, total: 185 });
      expect(fail).not.toHaveBeenCalled();
      expect(worker.terminated).toBe(false);
    }

    expect(states.some((s) => s.detail.includes("160/185"))).toBe(true);
    worker.emit({ type: "ready" });
    worker.emit({ id: initMsg!.id, value: [] });
    await vi.advanceTimersByTimeAsync(10);

    expect(fail).not.toHaveBeenCalled();
    expect(states.at(-1)?.detail).toContain("Roslyn · app/App.csproj");
    binding.dispose();
  });

  it("reuses warm Roslyn worker across tab switches without terminating it", async () => {
    const fs = fixture({
      "app/App.csproj": '<Project Sdk="Microsoft.NET.Sdk"></Project>',
      "app/A.cs": "class A {}",
      "app/B.cs": "class B {}",
    });
    const { api } = fakeMonaco();
    const fail = vi.fn();

    const b1 = bindCSharpProject(api, fakeModel("class A {}"), {
      reader: fs,
      entry: buffer("app/A.cs", "class A {}"),
      tabs: () => [],
      valid: () => true,
      state: vi.fn(),
      open: vi.fn(),
      fail,
    });
    await vi.advanceTimersByTimeAsync(50);
    const worker = FakeWorker.instances[0]!;
    const init1 = worker.posted.find(
      (m): m is { id: number; kind: string } =>
        typeof m === "object" && m !== null && (m as { kind?: string }).kind === "initialize",
    )!;
    worker.emit({ type: "ready" });
    worker.emit({ id: init1.id, value: [] });
    await vi.advanceTimersByTimeAsync(10);

    // 切换标签页释放旧绑定后立刻建立新绑定，应复用同一个已预热 Worker。
    b1.dispose();
    expect(worker.terminated).toBe(false);

    const b2 = bindCSharpProject(api, fakeModel("class B {}"), {
      reader: fs,
      entry: buffer("app/B.cs", "class B {}"),
      tabs: () => [],
      valid: () => true,
      state: vi.fn(),
      open: vi.fn(),
      fail,
    });
    await vi.advanceTimersByTimeAsync(50);
    expect(FakeWorker.instances).toHaveLength(1);
    expect(worker.terminated).toBe(false);

    const inits = worker.posted.filter(
      (m): m is { id: number; kind: string } =>
        typeof m === "object" && m !== null && (m as { kind?: string }).kind === "initialize",
    );
    expect(inits).toHaveLength(2);
    worker.emit({ id: inits[1]!.id, value: [] });
    await vi.advanceTimersByTimeAsync(10);
    expect(fail).not.toHaveBeenCalled();

    b2.dispose();
    // 闲置超过 60 秒后自动释放 Worker 内存。
    await vi.advanceTimersByTimeAsync(60_000);
    expect(worker.terminated).toBe(true);
  });

  it("reports startup timeout and resets worker when download stalls", async () => {
    const fs = fixture({
      "app/App.csproj": '<Project Sdk="Microsoft.NET.Sdk"></Project>',
      "app/Program.cs": "class Program {}",
    });
    const { api } = fakeMonaco();
    const fail = vi.fn();

    bindCSharpProject(api, fakeModel("class Program {}"), {
      reader: fs,
      entry: buffer("app/Program.cs", "class Program {}"),
      tabs: () => [],
      valid: () => true,
      state: vi.fn(),
      open: vi.fn(),
      fail,
    });

    await vi.advanceTimersByTimeAsync(46_000);
    expect(fail).toHaveBeenCalledWith("C# 项目分析加载超时，请检查网络连接后重试");
    expect(FakeWorker.instances[0]!.terminated).toBe(true);
  });
});
