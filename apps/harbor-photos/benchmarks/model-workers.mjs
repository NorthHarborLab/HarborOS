// Both arguments are signed or isolated server/linux-x64 directories. No user photos enter the test.
import { strict as assert } from "node:assert";
import { execFileSync } from "node:child_process";
import { performance } from "node:perf_hooks";
import { resolve } from "node:path";

const [before, after] = process.argv.slice(2);
if (!before || !after) throw Error("usage: node model-workers.mjs <old-worker-dir> <new-worker-dir>");

function invoke(directory, script, args, input) {
  return execFileSync(process.execPath, ["--max-old-space-size=384", script, ...args], {
    cwd: resolve(directory),
    env: { PATH: "/usr/bin:/bin", TZ: "UTC", OMP_THREAD_LIMIT: "1" },
    maxBuffer: 1024 * 1024,
    timeout: 120_000,
    input,
  });
}

function cases(script, count, edge) {
  return Array.from({ length: count }, (_, index) => {
    const rgb = Buffer.alloc(edge * edge * 3, index % 2 ? 190 : 26);
    for (let i = 1; i < rgb.length; i += 3) rgb[i] = (i + index * 71) & 255;
    const frame = Buffer.concat([Buffer.from(`P6\n${edge} ${edge}\n255\n`), rgb]);
    if (script === "privacy.mjs") return { sample: frame, flags: 0, args: [] };
    const sample = Buffer.concat([Buffer.alloc(4), frame]);
    return { sample, flags: 14, args: ["scene", "place", "people"] };
  });
}

function batch(script, tests) {
  const data = tests.map(({ sample, flags }, i) => {
    const head = Buffer.alloc(12);
    head.writeUInt32LE(sample.length);
    head.writeUInt32LE(i + 1, 4);
    head.writeUInt32LE(flags, 8);
    return Buffer.concat([head, sample]);
  });
  const out = invoke(after, script, ["--serve"], Buffer.concat(data));
  let offset = 0;
  const replies = tests.map((_, i) => {
    const size = out.readUInt32LE(offset);
    assert.ok(size > 0 && size <= 131072);
    assert.equal(out.readUInt32LE(offset + 4), i + 1);
    offset += 8;
    const result = JSON.parse(out.subarray(offset, offset + size));
    offset += size;
    return result;
  });
  assert.equal(offset, out.length);
  return replies;
}

for (const script of ["privacy.mjs", "analyze.mjs"]) {
  const tests = cases(script, 6, script === "privacy.mjs" ? 320 : 512);
  const start = performance.now();
  const expected = tests.map(({ sample, args }) => JSON.parse(invoke(before, script, args, sample)));
  const cold = performance.now() - start;
  const warmStart = performance.now();
  const replies = batch(script, tests);
  const warm = performance.now() - warmStart;
  assert.deepEqual(replies, expected);
  assert.deepEqual(JSON.parse(invoke(after, script, tests[0].args, tests[0].sample)), expected[0]);
  console.log(JSON.stringify({
    script, frames: tests.length, oneShotMs: Math.round(cold), reusedMs: Math.round(warm),
    speedup: +(cold / warm).toFixed(2), identical: true,
  }));
}
