import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import path from "node:path";
import { tmpdir } from "node:os";
import { closeSync, mkdtempSync, openSync, rmSync, writeFileSync } from "node:fs";
import { test } from "node:test";

const root = process.env.MISTYBERRY_STAGE_PARENT;
if (!root) throw Error("请设置 MISTYBERRY_STAGE_PARENT 为已审核的候选包父目录");
const worker = path.resolve(root, "mistyberry-photos/server/linux-x64/details.mjs");

function run(metadata, pixels, ...flags) {
  const length = Buffer.alloc(4);
  length.writeUInt32LE(metadata.length);
  const folder = mkdtempSync(path.join(tmpdir(), "mistyberry-metadata-"));
  const file = path.join(folder, "fixture");
  try {
    writeFileSync(file, Buffer.concat([length, metadata, pixels]));
    const input = openSync(file, "r");
    try {
      const result = spawnSync(process.execPath, [worker, ...flags], {
        stdio: [input, "pipe", "pipe"],
        env: { TZ: "UTC" },
        encoding: "utf8",
        timeout: 8000,
      });
      assert.ifError(result.error);
      assert.equal(result.status, 0, result.stderr);
      return JSON.parse(result.stdout);
    } finally {
      closeSync(input);
    }
  } finally {
    rmSync(folder, { recursive: true });
  }
}

// 合成 TIFF 元数据。第一个目录只记录制造商、机型和 EXIF 子目录指针。
function fixture() {
  const data = Buffer.alloc(256);
  data.write("II");
  data.writeUInt16LE(42, 2);
  data.writeUInt32LE(8, 4);
  data.writeUInt16LE(3, 8);
  data.writeUInt16LE(3, 50);
  let address = 100;
  function ascii(entry, tag, text) {
    data.writeUInt16LE(tag, entry);
    data.writeUInt16LE(2, entry + 2);
    data.writeUInt32LE(text.length + 1, entry + 4);
    data.writeUInt32LE(address, entry + 8);
    data.write(text, address, "ascii");
    address += text.length + 1;
  }
  ascii(10, 0x010f, "MistyBerry");
  ascii(22, 0x0110, "Test Camera");
  data.writeUInt16LE(0x8769, 34);
  data.writeUInt16LE(4, 36);
  data.writeUInt32LE(1, 38);
  data.writeUInt32LE(50, 42);
  ascii(52, 0x9003, "2026:12:27 00:15:00");
  ascii(64, 0x9011, "+08:00");
  ascii(76, 0xa434, "Test Lens");
  return data;
}

test("候选包读取机型和镜头，跨日偏移只计算一次", () => {
  const meta = run(fixture(), Buffer.alloc(0), "metadata");
  assert.deepEqual(meta, {
    camera: "MistyBerry Test Camera",
    lens: "Test Lens",
    zone: "+08:00",
    taken: Date.UTC(2026, 11, 26, 16, 15),
  });
});

test("独立启用相似指纹不会返回相机信息", () => {
  const pixels = Buffer.concat([Buffer.from("P6\n9 8\n255\n"), Buffer.alloc(9 * 8 * 3, 64)]);
  const visual = run(Buffer.alloc(0), pixels, "visual");
  assert.deepEqual(visual, { visual: "0000000000000000404040" });
  assert.deepEqual(run(fixture(), pixels, "visual", "metadata"), {
    ...visual, ...run(fixture(), Buffer.alloc(0), "metadata"),
  });
});
