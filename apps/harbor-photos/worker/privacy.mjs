// Only a downscaled RGB frame enters this process. Never emit boxes, labels or media.
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import ort from "./ort/dist/index.js";

let model;
async function inspect(ppm, flags = 0) {
  if (flags !== 0) throw Error("flags");
  model ??= await ort.InferenceSession.create(
    fileURLToPath(new URL("./320n.onnx", import.meta.url)),
    {
      executionProviders: ["cpu"],
      intraOpNumThreads: 1,
      interOpNumThreads: 1,
    },
  );
  const header = /^P6\n(\d+) (\d+)\n255\n/.exec(ppm.toString("ascii", 0, 32));
  if (!header) throw Error("frame");
  const w = Number(header[1]),
    h = Number(header[2]),
    size = Math.max(w, h);
  if (!w || !h || size > 320 || ppm.length !== header[0].length + w * h * 3) throw Error("shape");
  const plane = 320 * 320;
  const input = new Float32Array(plane * 3);
  for (let i = 0; i < plane; i++) {
    const x = Math.floor(((i % 320) * size) / 320),
      y = Math.floor((Math.floor(i / 320) * size) / 320);
    if (x >= w || y >= h) continue;
    for (let c = 0; c < 3; c++)
      input[c * plane + i] = ppm[header[0].length + (y * w + x) * 3 + c] / 255;
  }
  const tensor = new ort.Tensor("float32", input, [1, 3, 320, 320]);
  let output;
  try {
    output = (await model.run({ [model.inputNames[0]]: tensor }))[model.outputNames[0]];
    if (output.dims.join() !== "1,22,2100") throw Error("model");
    let score = 0;
    for (const label of [2, 3, 4, 6, 14]) {
      for (let i = 0; i < 2100; i++) score = Math.max(score, output.data[(label + 4) * 2100 + i]);
    }
    if (!Number.isFinite(score) || score > 1) throw Error("score");
    return { score };
  } finally {
    input.fill(0);
    tensor.dispose();
    output?.dispose();
  }
}

if (process.argv[2] === "--serve") {
  const { serve } = await import("./frames.mjs");
  await serve(320 * 320 * 3 + 80, inspect);
} else {
  process.stdout.write(JSON.stringify(await inspect(readFileSync(0))));
}
