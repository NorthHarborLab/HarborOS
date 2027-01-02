// Local evaluation only. Keep all identifiers, prompts, original bytes and embeddings out of reports.
import { spawn, execFileSync } from "node:child_process";
import {
  existsSync,
  openSync,
  closeSync,
  constants,
  realpathSync,
  readFileSync,
  statSync,
  fstatSync,
  readSync,
} from "node:fs";
import { join, resolve, relative, isAbsolute } from "node:path";
import { createInterface } from "node:readline";
import { fileURLToPath } from "node:url";
import { once } from "node:events";
import { loadavg } from "node:os";

function check(value) {
  if (!value) throw Error("Invalid input");
}
const nonempty = (x) => typeof x === "string" && x.trim().length > 0;
export function validate(data) {
  check(
    data?.version === 1 &&
      Array.isArray(data.images) &&
      data.images.length > 0 &&
      Array.isArray(data.queries) &&
      data.queries.length > 0,
  );
  const ids = new Set(),
    files = new Set(),
    queries = new Set();
  for (const item of data.images) {
    check(
      nonempty(item.id) &&
        !ids.has(item.id) &&
        nonempty(item.file) &&
        !isAbsolute(item.file) &&
        !item.file.split("/").includes("..") &&
        !files.has(item.file),
    );
    ids.add(item.id);
    files.add(item.file);
  }
  for (const { text, relevant } of data.queries) {
    check(
      nonempty(text) &&
        text.length <= 160 &&
        !queries.has(text.trim()) &&
        Array.isArray(relevant) &&
        relevant.length > 0 &&
        new Set(relevant).size === relevant.length &&
        relevant.every((id) => ids.has(id)),
    );
    queries.add(text.trim());
  }
}
function normalize(values) {
  check(Array.isArray(values) && values.length === 512 && values.every(Number.isFinite));
  const norm = Math.hypot(...values);
  check(norm > 0 && Number.isFinite(norm));
  return Float32Array.from(values, (x) => x / norm);
}
// Stable order on ties. Each relevant item counts at most once, and all annotated positives count in the denominator.
export function score(images, query, relevant) {
  const hits = images
    .map(({ id, vector }) => {
      let sum = 0;
      for (let k = 0; k < query.length; k++) sum += vector[k] * query[k];
      return { id, sim: sum };
    })
    .sort((a, b) => b.sim - a.sim);
  const correct = hits.slice(0, 10).filter((hit) => relevant.includes(hit.id)).length;
  const rank = hits.findIndex((hit) => relevant.includes(hit.id)) + 1;
  return {
    correct,
    recall: correct / relevant.length,
    firstPositiveRank: rank,
    firstImage: images.findIndex((row) => row.id === hits[0].id) + 1,
  };
}
function memory(pid) {
  const status = readFileSync("/proc/" + pid + "/status", "utf8");
  const peak = Number(/VmHWM:\s+(\d+) kB/.exec(status)?.[1]);
  const resident = Number(/VmRSS:\s+(\d+) kB/.exec(status)?.[1]);
  check(Number.isFinite(peak) && Number.isFinite(resident));
  return { peakMiB: rounded(peak / 1024), rssMiB: rounded(resident / 1024) };
}
async function idleExit(child, exited) {
  const start = performance.now(),
    samples = [];
  const tick = () => {
    if (child.exitCode === null && existsSync("/proc/" + child.pid + "/status")) {
      try {
        samples.push({
          seconds: rounded((performance.now() - start) / 1000),
          rssMiB: memory(child.pid).rssMiB,
        });
      } catch {
        // The process may exit between checking /proc and reading it.
      }
    }
  };
  tick();
  const interval = setInterval(tick, 15000);
  const timeout = setTimeout(() => child.kill("SIGKILL"), 150000);
  try {
    const [code, signal] = await exited;
    return {
      samples,
      afterMs: rounded(performance.now() - start),
      code,
      signal,
      released: code === 0 && !existsSync("/proc/" + child.pid + "/status"),
    };
  } finally {
    clearInterval(interval);
    clearTimeout(timeout);
  }
}
export function rankReport(rows) {
  const ranks = rows.map((r) => r.firstPositiveRank).sort((a, b) => a - b);
  return {
    top1: ranks.filter((v) => v === 1).length,
    p50: ranks[Math.ceil(rows.length * 0.5) - 1],
    p95: ranks[Math.ceil(rows.length * 0.95) - 1],
    worst: ranks.at(-1),
    misses: rows.flatMap((r, i) =>
      r.correct > 0 ? [] : [{ query: i + 1, rank: r.firstPositiveRank, firstImage: r.firstImage }],
    ),
  };
}
export function decode(root, file, seen) {
  const path = realpathSync(join(root, file));
  const local = relative(root, path);
  check(!local.startsWith("..") && !isAbsolute(local) && !seen.has(path));
  seen.add(path);
  const fd = openSync(path, constants.O_RDONLY | constants.O_NOFOLLOW);
  try {
    const stat = fstatSync(fd);
    check(stat.isFile() && stat.size > 0 && stat.size <= 128 * 1024 * 1024);
    const head = Buffer.alloc(12);
    check(readSync(fd, head, 0, 12, 0) === 12);
    const format =
      head[0] === 255 && head[1] === 216
        ? "jpeg_pipe"
        : head[0] === 137 && head.toString("ascii", 1, 4) === "PNG"
          ? "png_pipe"
          : head.toString("ascii", 0, 4) === "RIFF" && head.toString("ascii", 8, 12) === "WEBP"
            ? "webp_pipe"
            : null;
    check(format);
    const frame = execFileSync(
      "ffmpeg",
      [
        "-v",
        "error",
        "-nostdin",
        "-threads",
        "1",
        "-filter_threads",
        "1",
        "-max_alloc",
        "268435456",
        "-protocol_whitelist",
        "pipe",
        "-f",
        format,
        "-i",
        "pipe:0",
        "-map",
        "0:v:0",
        "-frames:v",
        "1",
        "-an",
        "-sn",
        "-vf",
        "scale=224:224:flags=bicubic",
        "-pix_fmt",
        "rgb24",
        "-threads",
        "1",
        "-c:v",
        "ppm",
        "-f",
        "image2pipe",
        "pipe:1",
      ],
      { stdio: [fd, "pipe", "ignore"], maxBuffer: 256 * 1024, timeout: 30000 },
    );
    check(frame.length === 224 * 224 * 3 + 15);
    return frame.toString("base64");
  } finally {
    closeSync(fd);
  }
}
const rounded = (x, digits = 3) => +x.toFixed(digits);
export const summary = (times) => {
  const sorted = times.slice().sort((a, b) => a - b);
  return {
    meanMs: rounded(times.reduce((a, b) => a + b, 0) / times.length),
    p50Ms: rounded(sorted[Math.ceil(times.length * 0.5) - 1]),
    p95Ms: rounded(sorted[Math.ceil(times.length * 0.95) - 1]),
  };
};
async function evaluate(labels, folder, worker, model, ...options) {
  check(options.every((o) => ["--wait-idle", "--compare-template"].includes(o)));
  const load = [loadavg()[0]];
  const root = realpathSync(folder);
  check(
    statSync(root).isDirectory() &&
      statSync(labels).size <= 32 * 1024 * 1024 &&
      statSync(worker).isFile() &&
      statSync(model).isFile(),
  );
  const data = JSON.parse(readFileSync(labels, "utf8"));
  validate(data);
  const start = performance.now();
  const child = spawn(process.execPath, [resolve(worker), resolve(model)], {
    stdio: ["pipe", "pipe", "ignore"],
  });
  const exited = once(child, "close");
  const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
  child.stdin.on("error", () => child.kill());
  const send = async (request) => {
    const timeout = setTimeout(() => child.kill("SIGKILL"), 120000);
    try {
      child.stdin.write(JSON.stringify(request) + "\n");
      const line = await lines.next();
      check(!line.done);
      return normalize(JSON.parse(line.value).vector);
    } finally {
      clearTimeout(timeout);
    }
  };
  try {
    const times = [],
      queries = [],
      images = [],
      seen = new Set();
    for (const item of data.images) {
      const before = performance.now();
      const vector = await send({ frame: decode(root, item.file, seen) });
      times.push(performance.now() - before);
      images.push({ id: item.id, vector });
      if (images.length % 50 === 0) console.error(images.length, "/", data.images.length);
    }
    const indexed = performance.now();
    load.push(loadavg()[0]);
    const imageMemory = memory(child.pid);
    const rows = [],
      texts = [];
    let macro = 0,
      hits = 0,
      correct = 0,
      positives = 0;
    for (const { text, relevant } of data.queries) {
      const before = performance.now();
      const query = await send({ query: text });
      const row = score(images, query, relevant);
      queries.push(performance.now() - before);
      rows.push(row);
      texts.push(query);
      macro += row.recall;
      correct += row.correct;
      positives += relevant.length;
      if (row.correct > 0) hits++;
    }
    const finish = performance.now();
    load.push(loadavg()[0]);
    const queryMemory = memory(child.pid);
    const benchmarkPeakMiB = rounded(process.resourceUsage().maxRSS / 1024);
    const alternatives = [];
    if (options.includes("--compare-template")) {
      const templated = [],
        combined = [],
        contrast = [],
        delays = [];
      const generic = await send({ query: "一张照片" });
      for (const [i, { text, relevant }] of data.queries.entries()) {
        const prompt = "一张" + text + "的照片";
        check(prompt.length <= 160);
        const before = performance.now();
        const v = await send({ query: prompt });
        templated.push(score(images, v, relevant));
        delays.push(performance.now() - before);
        const mixture = normalize(Array.from(v, (x, k) => x + texts[i][k]));
        combined.push(score(images, mixture, relevant));
        const focused = normalize(Array.from(v, (x, k) => x + texts[i][k] - generic[k]));
        contrast.push(score(images, focused, relevant));
      }
      for (const [name, records] of [
        ["template", templated],
        ["ensemble", combined],
        ["ensemble-minus-generic", contrast],
      ]) {
        alternatives.push({
          name,
          macroRecallAt10: rounded(
            records.reduce((sum, r) => sum + r.recall, 0) / records.length,
            6,
          ),
          hitRateAt10: rounded(records.filter((r) => r.correct > 0).length / records.length, 6),
          firstPositive: rankReport(records),
          ...(name === "template" ? { query: summary(delays) } : {}),
        });
      }
    }
    let idle;
    if (options.includes("--wait-idle")) {
      console.error("Waiting up to 150s for the model worker to exit with input still open");
      idle = await idleExit(child, exited);
    } else {
      child.stdin.end();
      check((await exited)[0] === 0);
    }
    return {
      images: images.length,
      queries: queries.length,
      correct,
      positives,
      macroRecallAt10: rounded(macro / queries.length, 6),
      microRecallAt10: rounded(correct / positives, 6),
      hitRateAt10: rounded(hits / queries.length, 6),
      image: { ...summary(times), firstMs: rounded(times[0]), totalMs: rounded(indexed - start) },
      query: { ...summary(queries), totalMs: rounded(finish - indexed) },
      totalMs: rounded(finish - start),
      workerPeakMiB: queryMemory.peakMiB,
      rssAfterImagesMiB: imageMemory.rssMiB,
      rssAfterQueriesMiB: queryMemory.rssMiB,
      benchmarkPeakMiB,
      load1: load,
      firstPositive: rankReport(rows),
      idle,
      ...(alternatives.length ? { alternatives } : {}),
    };
  } finally {
    if (child.exitCode === null) child.kill();
  }
}
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    check(process.argv.length >= 6);
    console.log(JSON.stringify(await evaluate(...process.argv.slice(2)), null, 2));
  } catch {
    console.error("评测失败，请检查本机授权标注、图片、FFmpeg、工作器和已核验模型。");
    process.exitCode = 1;
  }
}
