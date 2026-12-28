// No ground truth. Never pass these counts to the accuracy evaluator.
import { runLocal } from "./faces.mjs";
import { fileURLToPath } from "node:url";
const images = Array.from({ length: 6 }, (_, index) => ({
  id: String(index + 1),
  file: "sample" + (index + 1) + ".jpg",
  faces: [],
}));
for (const { name, images: rows, elapsedMs, peakKiB } of await runLocal(
  { version: 1, images },
  fileURLToPath(new URL("../web/node_modules/@vladmandic/face-api/demo", import.meta.url)),
)) {
  console.log(
    JSON.stringify({
      name,
      frames: rows.length,
      detections: rows.reduce((n, row) => n + row.faces.length, 0),
      coldTotalMs: Math.round(elapsedMs),
      peakKiB,
    }),
  );
}
