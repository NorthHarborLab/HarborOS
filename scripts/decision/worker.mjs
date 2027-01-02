import { createHash } from "node:crypto";
import { readFileSync, existsSync } from "node:fs";
import { createInterface } from "node:readline";


// The worker never receives candidate IDs, caller identity, credentials or alternate routes.
const [version, digest, mode] = process.argv.slice(2);
const bytes = readFileSync("/weights");
if (createHash("sha256").update(bytes).digest("hex") !== digest) throw Error("digest");
const meta = JSON.parse(bytes);
if (meta.version !== version || meta.labels.join("/") !== "仅本轮/项目偏好/待确认")
  throw Error("schema");
if (existsSync("/var/lib") || existsSync("/home") || existsSync("/run/mistyberry") ||
    readFileSync("/proc/net/dev", "utf8").split("\n").slice(2).some(l => l.trim() && !/^\s*lo:/.test(l)))
  throw Error("isolation");

const { default: ort } = await import("./ort/dist/index.js");
const session = await ort.InferenceSession.create(Buffer.from(meta.model, "base64"), {
  executionProviders: ["cpu"], intraOpNumThreads: 1, interOpNumThreads: 1,
});
const vocab = new Map(meta.vocab.map((s, i) => [s, i]));
const int8 = meta.precision === "int8";
async function predict(query) {
  const chars = Array.from(query);
  if (!chars.length || chars.length > meta.maxChars) return 0;
  // Explicit alternatives and negated instructions are outside this classifier's task.
  if (/还是|或者|不要|并非|取消|别再|并不|不是|禁止|不想/.test(query)) return 0;
  const x = new (int8 ? Uint8Array : Float32Array)(vocab.size + 1);
  x[vocab.size] = 1;
  for (let i = 0; i < chars.length; i++) {
    for (const gram of [chars[i], chars[i] + (chars[i + 1] ?? "")]) {
      const index = vocab.get(gram);
      if (index !== undefined) x[index] = 1;
    }
  }
  const { scores } = await session.run({ x: new ort.Tensor(int8 ? "uint8" : "float32", x, [1, x.length]) });
  if (scores.type !== "float32" || scores.dims.join(",") !== "1,3" ||
      scores.data.some(v => !Number.isFinite(v) || v < 0 || v > 1)) throw Error("scores");
  const [best, second] = [...scores.data].sort((a, b) => b - a);
  if (best < meta.threshold || second >= meta.second) return 0;
  return scores.data.indexOf(best) + 1;
}

for (const [s, expected] of [["这次用英文", 1], ["本项目默认中文", 2], ["等我确认", 3], ["天气怎么样", 0]]) {
  if (await predict(s) !== expected) throw Error("self_test");
}
if (mode === "check") {
  console.log("ready");
} else {
  for await (const line of createInterface({ input: process.stdin, terminal: false })) {
    if (line.length > 11000) throw Error("frame");
    process.stdout.write(Buffer.from([await predict(Buffer.from(line, "base64").toString("utf8"))]));
  }
}
