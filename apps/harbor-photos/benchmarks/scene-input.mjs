// This stdout is a private pipe to the test runner, never a user-facing report.
import { spawn } from "node:child_process";
import { createInterface } from "node:readline";
import { once } from "node:events";
import { readFileSync, realpathSync, statSync } from "node:fs";
import { decode } from "./semantic.mjs";
const [, , worker, model, labels, folder] = process.argv;
const synthetic = labels === "--colors";
if (!synthetic && (statSync(labels).size > 33554432 || !folder)) throw Error("Invalid data");
const images = synthetic
  ? [
      [0, 170, 40],
      [5, 100, 240],
      [210, 160, 22],
      [35, 35, 35],
      [225, 225, 225],
    ].map((rgb) => ({ rgb, scenes: [] }))
  : JSON.parse(readFileSync(labels, "utf8")).images;
if (!Array.isArray(images) || !images.length) throw Error("Empty input");
const root = synthetic ? null : realpathSync(folder);
const seen = new Set();
const child = spawn(process.execPath, [worker, model], { stdio: ["pipe", "pipe", "ignore"] });
const output = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
const exit = once(child, "close");
try {
  for (const image of images) {
    if (!Array.isArray(image.scenes)) throw Error("Missing ground truth");
    const frame = synthetic
      ? Buffer.concat([
          Buffer.from("P6\n224 224\n255\n"),
          Buffer.alloc(224 * 224 * 3, Buffer.from(image.rgb)),
        ]).toString("base64")
      : decode(root, image.file, seen);
    const timer = setTimeout(() => child.kill("SIGKILL"), 120000);
    try {
      child.stdin.write(JSON.stringify({ frame }) + "\n");
      const result = JSON.parse((await output.next()).value);
      if (result.vector?.length !== 512 || !result.vector.every(Number.isFinite))
        throw Error("Bad vector");
      process.stdout.write(
        JSON.stringify({
          expected: image.scenes,
          ocr: image.ocr?.slice(0, 1024) ?? "",
          vector: result.vector,
        }) + "\n",
      );
    } finally {
      clearTimeout(timer);
    }
  }
  child.stdin.end();
  if ((await exit)[0] !== 0) throw Error("Worker failed");
} finally {
  child.kill();
}
