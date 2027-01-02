// Offline evaluation. No paths, identifiers, coordinates or embeddings are included in reports.
import {
  openSync,
  closeSync,
  readSync,
  constants,
  fstatSync,
  readFileSync,
  realpathSync,
  statSync,
  mkdtempSync,
  copyFileSync,
  rmSync,
} from "node:fs";
import { join, relative, resolve, isAbsolute, dirname } from "node:path";
import { tmpdir } from "node:os";
import { fileURLToPath } from "node:url";
import { execFile, execFileSync } from "node:child_process";

function check(valid) {
  if (!valid) throw Error("标注、运行记录或目录无效，请检查评测说明。");
}
function validBox(box) {
  return (
    Array.isArray(box) &&
    box.length === 4 &&
    box.every(Number.isFinite) &&
    box[0] >= 0 &&
    box[1] >= 0 &&
    box[2] > 0 &&
    box[3] > 0 &&
    box[0] + box[2] <= 1.00001 &&
    box[1] + box[3] <= 1.00001
  );
}
function iou([x, y, w, h], [u, v, a, b]) {
  const overlap =
    Math.max(0, Math.min(x + w, u + a) - Math.max(x, u)) *
    Math.max(0, Math.min(y + h, v + b) - Math.max(y, v));
  return overlap / (w * h + a * b - overlap);
}
function pairBoxes(expected, predicted) {
  const matches = new Map(),
    assigned = new Set(),
    scores = [];
  for (const [index, face] of predicted.entries())
    for (const truth of expected) {
      const score = iou(face.box, truth.box);
      if (score >= 0.5) scores.push({ index, truth, score });
    }
  for (const { index, truth } of scores.sort((a, b) => b.score - a.score)) {
    if (assigned.has(truth) || matches.has(index)) continue;
    matches.set(index, truth.person);
    assigned.add(truth);
  }
  return matches;
}
const divide = (a, b) => (b ? +(a / b).toFixed(6) : null);
function increment(map, key) {
  const n = map.get(key) ?? 0;
  map.set(key, n + 1);
  return n;
}
function distance(x, y) {
  let s = 0;
  for (let k = 0; k < 128; k++) {
    const d = x[k] - y[k];
    s += d * d;
  }
  return Math.sqrt(s);
}
function cluster(images, limit, threshold, legacy) {
  let detected = 0,
    truthCount = 0,
    matched = 0,
    review = 0,
    samePerson = 0,
    sameCluster = 0,
    correctPairs = 0,
    next = 0;
  const truth = new Map(),
    clusters = new Map(),
    cross = new Map(),
    representatives = new Map(),
    accepted = new Map();
  for (const image of images) {
    const faces = image.faces.slice(0, limit);
    const pairs = pairBoxes(image.expected, faces);
    detected += faces.length;
    truthCount += image.expected.length;
    matched += pairs.size;
    const assigned = new Set(),
      newReps = [];
    for (const [index, face] of faces.entries()) {
      const nearest = [];
      for (const [id, vectors] of representatives) {
        const d = Math.min(...vectors.map((x) => distance(x.descriptor, face.descriptor)));
        if (d < 0.56) nearest.push({ id, d });
      }
      nearest.sort((a, b) => a.d - b.d);
      const first = nearest[0],
        second = nearest[1];
      const confident =
        first &&
        first.d < threshold &&
        (legacy ||
          (!face.review && !assigned.has(first.id) && (!second || second.d - first.d > 0.04)));
      const cluster = confident ? first.id : next++;
      assigned.add(cluster);
      if (legacy || (!face.review && (!first || confident))) {
        newReps.push({ cluster, face });
        increment(accepted, cluster);
      } else review++;
      const person = pairs.get(index);
      if (person === undefined) continue;
      samePerson += increment(truth, person);
      sameCluster += increment(clusters, cluster);
      if (!cross.has(cluster)) cross.set(cluster, new Map());
      correctPairs += increment(cross.get(cluster), person);
    }
    for (const { cluster, face } of newReps) {
      const prior = representatives.get(cluster) ?? [];
      if (legacy && prior.length) continue;
      const candidates = [face, ...prior];
      candidates.sort((a,b) => (b.quality ?? 0) - (a.quality ?? 0));
      representatives.set(cluster, candidates.slice(0, 3));
    }
  }
  const single = [...accepted.values()].filter((n) => n === 1).length;
  return {
    mode: legacy ? "single" : "multi",
    limit,
    threshold,
    truth: truthCount,
    detected,
    matched,
    missed: truthCount - matched,
    falseDetections: detected - matched,
    detectionPrecision: divide(matched, detected),
    detectionRecall: divide(matched, truthCount),
    falseMergePairs: sameCluster - correctPairs,
    falseSplitPairs: samePerson - correctPairs,
    pairPrecision: divide(correctPairs, sameCluster),
    pairRecall: divide(correctPairs, samePerson),
    review,
    single,
    publishedFaces: detected - review - single,
    publishedPeople: accepted.size - single,
  };
}
function labels(input) {
  check(input.version === 1 && Array.isArray(input.images) && input.images.length > 0);
  const known = new Map();
  for (const image of input.images) {
    check(
      typeof image.id === "string" &&
        image.id &&
        !known.has(image.id) &&
        Array.isArray(image.faces) &&
        image.faces.every(
          (face) => typeof face.person === "string" && face.person && validBox(face.box),
        ),
    );
    known.set(image.id, image.faces);
  }
  return known;
}
export function evaluate(input) {
  const truth = labels(input);
  check(Array.isArray(input.runs) && input.runs.length > 0);
  return input.runs.map((run) => {
    check(
      typeof run.name === "string" &&
        /^[a-z0-9_.-]{1,40}$/i.test(run.name) &&
        Array.isArray(run.images) &&
        run.images.length === truth.size,
    );
    const indexed = new Map();
    for (const image of run.images) {
      check(
        truth.has(image.id) &&
          !indexed.has(image.id) &&
          Array.isArray(image.faces) &&
          image.faces.every(
            (x) =>
              validBox(x.box) &&
              Array.isArray(x.descriptor) &&
              x.descriptor.length === 128 &&
              x.descriptor.every((v) => Number.isFinite(v) && Math.abs(v) <= 4) &&
              (x.quality === undefined || (Number.isInteger(x.quality) && x.quality >= 0 && x.quality <= 100)) &&
              (x.review === undefined || typeof x.review === "boolean"),
          ),
      );
      indexed.set(image.id, image.faces);
    }
    const images = Array.from(truth, ([id, expected]) => ({ expected, faces: indexed.get(id) }));
    const rows = [cluster(images, 16, 0.48, true)];
    for (const limit of [8, 16, 32])
      for (const threshold of [0.4, 0.44, 0.48, 0.52, 0.56]) {
        rows.push(cluster(images, limit, threshold, false));
      }
    return {
      run: run.name,
      photos: images.length,
      imagesPerSecond:
        Number.isFinite(run.elapsedMs) && run.elapsedMs > 0
          ? divide(images.length * 1000, run.elapsedMs)
          : null,
      workerPeakMiB:
        Number.isFinite(run.peakKiB) && run.peakKiB > 0 ? divide(run.peakKiB, 1024) : null,
      rows,
    };
  });
}

// Use only the application's installed CPU bundle and the exact packaged worker source.
function decode(root, relativeName) {
  check(typeof relativeName === "string" && !isAbsolute(relativeName));
  const file = realpathSync(join(root, relativeName)),
    local = relative(root, file);
  check(!local.startsWith("..") && !isAbsolute(local));
  const fd = openSync(file, constants.O_RDONLY | constants.O_NOFOLLOW);
  try {
    const stat = fstatSync(fd);
    check(stat.isFile() && stat.size > 0 && stat.size <= 128 * 1024 * 1024);
    const input = Buffer.alloc(2);
    check(readSync(fd, input, 0, 2, 0) === 2);
    const format =
      input[0] === 255 && input[1] === 216
        ? "jpeg_pipe"
        : input[0] === 137 && input[1] === 80
          ? "png_pipe"
          : null;
    check(format);
    const rgb = execFileSync(
      "ffmpeg",
      [
        "-v",
        "error",
        "-threads",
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
        "scale='min(1024,iw)':'min(1024,ih)':force_original_aspect_ratio=decrease",
        "-map_metadata",
        "-1",
        "-threads",
        "1",
        "-f",
        "image2pipe",
        "-c:v",
        "ppm",
        "pipe:1",
      ],
      { maxBuffer: 4 * 1024 * 1024, timeout: 30000, stdio: [fd, "pipe", "ignore"] },
    );
    return Buffer.concat([Buffer.alloc(4), rgb]);
  } finally {
    closeSync(fd);
  }
}
function infer(args, input) {
  return new Promise((resolve, reject) => {
    const child = execFile(
      process.execPath,
      args,
      { maxBuffer: 1024 * 1024, timeout: 120000 },
      (err, stdout) => {
        if (err) reject(err);
        else resolve(stdout);
      },
    );
    child.stdin.on("error", reject);
    child.stdin.end(input);
  });
}
export async function runLocal(data, folder) {
  labels(data);
  const root = realpathSync(folder);
  check(statSync(root).isDirectory());
  const app = dirname(dirname(fileURLToPath(import.meta.url)));
  const modules = join(app, "web/node_modules");
  const face = join(modules, "@vladmandic/face-api");
  const dir = mkdtempSync(join(tmpdir(), "mistyberry-face-eval-"));
  try {
    copyFileSync(join(app, "worker/analyze.mjs"), join(dir, "analyze.mjs"));
    copyFileSync(join(app, "web/src/scene-colors.mjs"), join(dir, "scene-colors.mjs"));
    copyFileSync(join(app, "web/src/face-quality.mjs"), join(dir, "face-quality.mjs"));
    copyFileSync(join(face, "dist/face-api.esm.js"), join(dir, "face.mjs"));
    copyFileSync(join(modules, "exifr/dist/full.esm.mjs"), join(dir, "exif.mjs"));
    for (const net of [
      "tiny_face_detector",
      "ssd_mobilenetv1",
      "face_landmark_68_tiny",
      "face_recognition",
    ])
      for (const ext of [".bin", "-weights_manifest.json"]) {
        const name = net + "_model" + ext;
        copyFileSync(join(face, "model", name), join(dir, name));
      }
    const reports = [];
    for (const name of ["tiny", "ssd"]) {
      const start = performance.now();
      let peakKiB = 0;
      const images = [];
      for (const image of data.images) {
        const args = [
          "--max-old-space-size=384",
          join(dir, "analyze.mjs"),
          "people",
          "benchmark",
          name,
        ];
        const result = JSON.parse(await infer(args, decode(root, image.file)));
        peakKiB = Math.max(peakKiB, result.peakKiB);
        images.push({ id: image.id, faces: result.faces });
      }
      reports.push({ name, images, peakKiB, elapsedMs: performance.now() - start });
    }
    return reports;
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    const [, , file, option, folder] = process.argv;
    check(
      file &&
        statSync(file).size <= 128 * 1024 * 1024 &&
        (process.argv.length === 3 || (process.argv.length === 5 && option === "--images")),
    );
    const input = JSON.parse(readFileSync(file, "utf8"));
    if (folder) input.runs = await runLocal(input, folder);
    console.log(JSON.stringify(evaluate(input), null, 2));
  } catch {
    console.error("离线评测失败，请检查输入、权限、FFmpeg 和已锁定的前端依赖。");
    process.exitCode = 1;
  }
}
