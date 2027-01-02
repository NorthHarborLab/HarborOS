import { createHash } from "node:crypto";
import { execFile } from "node:child_process";
import { readFile, mkdir, readdir } from "node:fs/promises";
import { join } from "node:path";
import { promisify } from "node:util";
import { strict as assert } from "node:assert";

const run = promisify(execFile);
const convert = (args) =>
  run(
    "ffmpeg",
    ["-hide_banner", "-v", "error", "-nostdin", "-threads", "2", "-filter_threads", "2", ...args],
    { timeout: 150000 },
  );
export const count = 10000;
export const sources = ["landscape", "portrait"];
export const filename = (index) => String(Math.floor(index / 2)).padStart(5, "0") + ".jpg";

export async function samples(root) {
  const started = performance.now();
  const hashes = new Set();
  const items = Array(count);
  let bytes = 0;
  await Promise.all(
    sources.map(async (source, side) => {
      const dir = join(root, source);
      await mkdir(dir);
      const pattern = side ? "360x640" : "640x360";
      await convert([
        "-f",
        "lavfi",
        "-i",
        "testsrc2=size=" + pattern + ":rate=30",
        "-vf",
        "drawtext=text='MistyBerry " +
          source +
          " %{n}':x=8:y=12:fontsize=26:fontcolor=white:box=1:boxcolor=black",
        "-frames:v",
        String(count / 2),
        "-q:v",
        "4",
        "-threads",
        "2",
        "-start_number",
        "0",
        join(dir, "%05d.jpg"),
      ]);
      for (let i = side; i < count; i += 2) {
        const path = filename(i);
        const data = await readFile(join(dir, path));
        const key = createHash("sha256").update(data).digest("hex");
        bytes += data.length;
        hashes.add(key);
        items[i] = {
          source,
          key,
          path,
          size: data.length,
          modified: Date.UTC(2026, 11, 27) - i * 3 * 3600000,
        };
      }
    }),
  );
  assert.equal(hashes.size, count, "All 10,000 originals must be distinct");
  return {
    items,
    metrics: { originals: hashes.size, bytes, prepareMs: Math.round(performance.now() - started) },
  };
}

// Cold pass builds the two fresh caches in parallel with the app. Only fully written files are served.
export async function thumbnails(root, cache) {
  const start = performance.now();
  await Promise.all(
    sources.map(async (source, side) => {
      const dir = join(cache, source);
      await mkdir(dir, { recursive: true });
      await convert([
        "-start_number",
        "0",
        "-i",
        join(root, source, "%05d.jpg"),
        "-vf",
        side ? "scale=144:256" : "scale=256:144",
        "-q:v",
        "5",
        "-threads",
        "2",
        "-atomic_writing",
        "1",
        "-start_number",
        "0",
        join(dir, "%05d.jpg"),
      ]);
      assert.equal((await readdir(dir)).length, count / 2);
    }),
  );
  return Math.round(performance.now() - start);
}
