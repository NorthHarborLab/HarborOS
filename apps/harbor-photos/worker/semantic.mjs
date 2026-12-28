// This file runs only in the private app process. Never send prompts, names or pictures to a network service.
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { createInterface } from "node:readline";
import ort from "./ort/dist/index.js";

const terms = [
  "猫",
  "狗",
  "鸟",
  "马",
  "熊猫",
  "昆虫",
  "花朵",
  "树木",
  "高山",
  "大海",
  "河流",
  "雪景",
  "日落",
  "夜景",
  "街道",
  "建筑",
  "室内",
  "汽车",
  "自行车",
  "火车",
  "飞机",
  "船",
  "食物",
  "饮料",
  "书籍",
  "屏幕截图",
  "文件",
  "人物",
  "其他",
];
const edge = 224,
  plane = edge * edge;
const mean = [0.48145466, 0.4578275, 0.40821073],
  std = [0.26862954, 0.26130258, 0.27577711];
let vocabulary;
async function boot() {
  const data = readFileSync(process.argv[2]);
  if (
    data.length !== 190951944 ||
    createHash("sha256").update(data).digest("hex") !==
      "bd75faefa22160d592a6de6edb8c7f8f9eaa2460bf1faa490cc5885dbafb5ed8"
  )
    throw Error("checksum");
  const words = data.toString("utf8", 0, 109540).trimEnd().split("\n");
  if (words.length !== 21128 || words[101] !== "[CLS]" || words[102] !== "[SEP]")
    throw Error("vocabulary");
  vocabulary = new Map(words.map((w, i) => [w, i]));
  return ort.InferenceSession.create(data.subarray(109540), {
    executionProviders: ["cpu"],
    intraOpNumThreads: 2,
    interOpNumThreads: 1,
    enableCpuMemArena: false,
  });
}

// BERT BasicTokenizer and greedy longest-prefix WordPiece for the pinned Chinese vocabulary.
function tokens(input) {
  const ids = [101];
  const words = input
    .normalize("NFD")
    .toLowerCase()
    .replace(/\p{Mn}/gu, "")
    .replace(/[\t\n\r]/g, " ")
    .replace(/[\p{C}\ufffd]/gu, "")
    .replace(/([\p{Script=Han}\p{P}!-/:-@[-`{-~])/gu, " $1 ")
    .trim()
    .split(/\s+/);
  for (const word of words) {
    const chars = Array.from(word),
      part = [];
    let start = 0;
    while (start < chars.length) {
      let end = chars.length,
        id;
      while (end > start) {
        id = vocabulary.get((start ? "##" : "") + chars.slice(start, end).join(""));
        if (id !== undefined) break;
        end--;
      }
      if (id === undefined) {
        part.splice(0, part.length, 100);
        break;
      }
      part.push(id);
      start = end;
    }
    ids.push(...part);
    if (ids.length >= 51) break;
  }
  return [...ids.slice(0, 51), 102];
}

const model = await boot();
async function encode(prompts, frame) {
  const rows = prompts.map(tokens);
  const width = Math.max(...rows.map((r) => r.length));
  const ids = new BigInt64Array(width * rows.length),
    mask = new BigInt64Array(ids.length);
  rows.forEach((row, i) =>
    row.forEach((id, j) => {
      ids[i * width + j] = BigInt(id);
      mask[i * width + j] = 1n;
    }),
  );
  const image = new Float32Array(plane * 3);
  if (frame) {
    const header = "P6\n224 224\n255\n";
    if (
      frame.length !== header.length + plane * 3 ||
      frame.toString("ascii", 0, header.length) !== header
    )
      throw Error("shape");
    for (let i = 0; i < plane; i++)
      for (let c = 0; c < 3; c++)
        image[c * plane + i] = (frame[header.length + 3 * i + c] / 255 - mean[c]) / std[c];
  }
  const shape = [rows.length, width];
  const name = frame ? "image_embeds" : "text_embeds";
  const result = (
    await model.run({
      input_ids: new ort.Tensor("int64", ids, shape),
      attention_mask: new ort.Tensor("int64", mask, shape),
      pixel_values: new ort.Tensor("float32", image, [1, 3, edge, edge]),
    })
  )[name];
  if (
    result.dims.join() !== [frame ? 1 : rows.length, 512].join() ||
    !result.data.every(Number.isFinite)
  )
    throw Error("model");
  return result.data;
}
let labels;
async function run(request) {
  if (typeof request.query === "string" && request.query.length <= 160)
    return { vector: Array.from(await encode([request.query])) };
  if (!labels) {
    labels = [];
    for (let start = 0; start < terms.length; start += 6) {
      const codes = await encode(terms.slice(start, start + 6).map((t) => "一张" + t + "的照片"));
      for (let i = 0; i < codes.length; i += 512) labels.push(codes.slice(i, i + 512));
    }
  }
  const vector = await encode(["照片"], Buffer.from(request.frame, "base64"));
  const scores = labels
    .map((row, id) => ({ id, score: row.reduce((s, x, k) => s + x * vector[k], 0) }))
    .sort((a, b) => b.score - a.score);
  const best = scores[0];
  // Never make ambiguous or out-of-vocabulary predictions automatic tags.
  const category =
    best.id === terms.length - 1 || best.score < 0.19 || best.score - scores[1].score < 0.008
      ? null
      : best.id;
  return { vector: Array.from(vector), category };
}
let idle;
function reset() {
  clearTimeout(idle);
  idle = setTimeout(() => process.exit(0), 120000);
  idle.unref();
}
reset();
for await (const line of createInterface({ input: process.stdin })) {
  clearTimeout(idle);
  const answer = await run(JSON.parse(line));
  process.stdout.write(JSON.stringify(answer) + "\n");
  reset();
}
