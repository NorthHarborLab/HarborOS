// 非安全上下文仍有 getRandomValues，但 .NET 的启动和缓存键计算还需要 SHA-256。
const roundConstants = new Uint32Array([
  0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
  0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
  0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
  0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
  0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
  0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
  0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
  0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
]);
const rotate = (n: number, bits: number) => (n >>> bits) | (n << (32 - bits));
async function digest(algorithm: AlgorithmIdentifier, data: BufferSource): Promise<ArrayBuffer> {
  const name = typeof algorithm === "string" ? algorithm : algorithm.name;
  if (name.toUpperCase() !== "SHA-256") throw new DOMException(name, "NotSupportedError");
  const source = ArrayBuffer.isView(data)
    ? new Uint8Array(data.buffer, data.byteOffset, data.byteLength)
    : new Uint8Array(data);
  const padded = new Uint8Array(Math.ceil((source.length + 9) / 64) * 64);
  padded.set(source);
  padded[source.length] = 0x80;
  const blocks = new DataView(padded.buffer);
  blocks.setBigUint64(padded.length - 8, BigInt(source.length) * 8n);
  const state = new Uint32Array([
    0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
  ]);
  const w = new Uint32Array(64);
  for (let offset = 0; offset < padded.length; offset += 64) {
    for (let i = 0; i < 16; i++) w[i] = blocks.getUint32(offset + 4 * i);
    for (let i = 16; i < 64; i++) {
      const x = w[i - 15]!,
        y = w[i - 2]!;
      const s0 = rotate(x, 7) ^ rotate(x, 18) ^ (x >>> 3);
      const s1 = rotate(y, 17) ^ rotate(y, 19) ^ (y >>> 10);
      w[i] = w[i - 16]! + s0 + w[i - 7]! + s1;
    }
    let a = state[0]!,
      b = state[1]!,
      c = state[2]!,
      d = state[3]!;
    let e = state[4]!,
      f = state[5]!,
      g = state[6]!,
      h = state[7]!;
    for (let i = 0; i < 64; i++) {
      const s1 = rotate(e, 6) ^ rotate(e, 11) ^ rotate(e, 25);
      const t1 = h + s1 + ((e & f) ^ (~e & g)) + roundConstants[i]! + w[i]!;
      const s0 = rotate(a, 2) ^ rotate(a, 13) ^ rotate(a, 22);
      const t2 = s0 + ((a & b) ^ (a & c) ^ (b & c));
      h = g;
      g = f;
      f = e;
      e = (d + t1) >>> 0;
      d = c;
      c = b;
      b = a;
      a = (t1 + t2) >>> 0;
    }
    for (const [i, value] of [a, b, c, d, e, f, g, h].entries()) state[i] = state[i]! + value;
  }
  const result = new DataView(new ArrayBuffer(32));
  state.forEach((value, i) => result.setUint32(i * 4, value));
  return result.buffer;
}

if (!globalThis.crypto?.subtle) {
  const native = globalThis.crypto;
  const subtle = { value: { digest }, configurable: true };
  // 保留原生 Crypto 实例及其方法。只读 getter 可由实例属性遮蔽。
  if (!native || !Reflect.defineProperty(native, "subtle", subtle)) {
    const fallback = { subtle: { digest }, getRandomValues: native?.getRandomValues?.bind(native) };
    Reflect.defineProperty(globalThis, "crypto", { value: fallback, configurable: true });
  }
}

interface Analyzer {
  Analyze(source: string, initialize: boolean): string;
  Query(kind: string, line: number, column: number): string;
}

interface DotnetRuntime {
  getConfig(): { mainAssemblyName: string };
  getAssemblyExports(
    name: string,
  ): Promise<{ MistyBerry: { Editor: { Roslyn: { BrowserAnalyzer: Analyzer } } } }>;
}

interface DotnetBuilder {
  withModuleConfig(config: {
    onDownloadResourceProgress?: (loaded: number, total: number) => void;
  }): DotnetBuilder;
  create(): Promise<DotnetRuntime>;
}

interface DotnetModule {
  dotnet: DotnetBuilder;
}
type AnalyzerMessage =
  | { kind: "warmup" }
  | ({ id: number } & (
      | { kind: "initialize"; project: unknown }
      | { kind: "change"; text: string }
      | { kind: "hover" | "completion" | "definition"; line: number; column: number }
    ));
async function start(): Promise<Analyzer> {
  // 安装后的 Worker 和框架目录位于同一 assets 目录，桌面模块 URL 带有版本前缀。
  const url = new URL(
    import.meta.env.DEV ? "/assets/csharp/dotnet.js" : "./csharp/dotnet.js",
    self.location.href,
  ).href;
  const { dotnet }: DotnetModule = await import(/* @vite-ignore */ url);
  const builder =
    typeof dotnet.withModuleConfig === "function"
      ? dotnet.withModuleConfig({
          onDownloadResourceProgress(loaded: number, total: number) {
            self.postMessage({ type: "progress", loaded, total });
          },
        })
      : dotnet;
  const runtime = await builder.create();
  const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  self.postMessage({ type: "ready" });
  return exports.MistyBerry.Editor.Roslyn.BrowserAnalyzer;
}
let runtime: Promise<Analyzer> | undefined;
let latestInitId = 0;
function ensureRuntime(): Promise<Analyzer> {
  if (!runtime) {
    runtime = start().catch((error) => {
      runtime = undefined;
      throw error;
    });
  }
  return runtime;
}
self.onmessage = async ({ data }: MessageEvent<AnalyzerMessage>) => {
  if (data.kind === "warmup") {
    try {
      await ensureRuntime();
    } catch {
      // 预热失败不提前报错，由随后的正式初始化请求重试并上报原因。
    }
    return;
  }
  if (data.kind === "initialize") {
    latestInitId = data.id;
  }
  try {
    const analyzer = await ensureRuntime();
    if (data.kind === "initialize" && data.id !== latestInitId) {
      self.postMessage({ id: data.id, cancelled: true });
      return;
    }
    const response =
      data.kind === "initialize"
        ? analyzer.Analyze(JSON.stringify(data.project), true)
        : data.kind === "change"
          ? analyzer.Analyze(data.text, false)
          : analyzer.Query(data.kind, data.line, data.column);
    self.postMessage({ id: data.id, value: JSON.parse(response) });
  } catch (error) {
    self.postMessage({
      id: data.id,
      failed: true,
      error: error instanceof Error ? error.message : String(error),
    });
  }
};
export {};
