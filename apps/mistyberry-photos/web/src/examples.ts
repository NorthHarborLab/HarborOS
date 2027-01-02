// 将 64×64 缩略图拆成 4×4 区, 每区包含 8 个无向梯度桶和 8 个颜色桶。
export function appearance(data: Uint8ClampedArray) {
  if (data.length !== 64 * 64 * 4) throw Error("unexpected-image-size");
  const gray = new Float32Array(4096);
  const bins = new Float32Array(256);
  for (let i = 0; i < 4096; i++)
    gray[i] = (data[i * 4]! + 2 * data[i * 4 + 1]! + data[i * 4 + 2]!) / 4;
  for (let y = 1; y < 63; y++)
    for (let x = 1; x < 63; x++) {
      const cell = ((y >> 4) * 4 + (x >> 4)) * 16;
      const i = y * 64 + x;
      const dx = gray[i + 1]! - gray[i - 1]!,
        dy = gray[i + 64]! - gray[i - 64]!;
      const gradient = Math.hypot(dx, dy);
      const bin = cell + ((Math.round((Math.atan2(dy, dx) * 8) / Math.PI) + 8) % 8);
      bins[bin] = bins[bin]! + Math.min(120, gradient);
      const r = data[i * 4]! / 255,
        g = data[i * 4 + 1]! / 255,
        b = data[i * 4 + 2]! / 255;
      // 以三线性分配减小因压缩和亮度扰动导致的色桶跳变。
      for (let c = 0; c < 8; c++) {
        const j = cell + 8 + c;
        bins[j] = bins[j]! + (c & 4 ? r : 1 - r) * (c & 2 ? g : 1 - g) * (c & 1 ? b : 1 - b);
      }
    }
  const output: number[] = [];
  for (let cell = 0; cell < 256; cell += 8) {
    const values = bins.subarray(cell, cell + 8);
    const sum = values.reduce((a, b) => a + b, 0);
    const scale = cell % 16 === 0 ? Math.min(sum / 1800, 1) : 1;
    for (const value of values)
      output.push(sum === 0 ? 0 : Math.round(255 * scale * Math.sqrt(value / sum)));
  }
  return output;
}

export async function sampleImage(data: Blob) {
  const bitmap = await createImageBitmap(data, {
    resizeWidth: 64,
    resizeHeight: 64,
    resizeQuality: "high",
  });
  try {
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = 64;
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    if (!ctx) throw Error();
    ctx.drawImage(bitmap, 0, 0, 64, 64);
    return appearance(ctx.getImageData(0, 0, 64, 64).data);
  } finally {
    bitmap.close();
  }
}
