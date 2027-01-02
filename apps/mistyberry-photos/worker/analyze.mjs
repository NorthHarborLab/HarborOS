import { sceneOf } from "./scene-colors.mjs";
// Worker receives a length-prefixed metadata sample and a downscaled PPM on stdin.
// No file paths, account identifiers or SDK credentials enter the decoder.
import { readFileSync, writeFileSync } from "node:fs";
import { parse } from "./exif.mjs";
import { describeFace } from "./face-quality.mjs";

let bundle;
async function loadBundle() {
  // Load the same self-contained CPU bundle as the browser, without a native TensorFlow addon.
  const runtime = process;
  globalThis.window = { document: {}, navigator: {} };
  globalThis.document = window.document;
  try {
    globalThis.process = undefined;
    return await import("./face.mjs");
  } finally {
    globalThis.process = runtime;
  }
}

async function detector(ssd) {
  if (!bundle) {
    bundle = await loadBundle();
    const { env, tf } = bundle;
    env.setEnv(env.createNodejsEnv());
    await tf.setBackend("cpu");
    await tf.ready();
  }
  const { tf, nets } = bundle;
  for (const [net, name] of [
    ssd ? [nets.ssdMobilenetv1, "ssd_mobilenetv1"] : [nets.tinyFaceDetector, "tiny_face_detector"],
    [nets.faceLandmark68TinyNet, "face_landmark_68_tiny"],
    [nets.faceRecognitionNet, "face_recognition"],
  ]) {
    if (net.isLoaded) continue;
    const bytes = readFileSync(new URL(name + "_model.bin", import.meta.url));
    const manifest = JSON.parse(
      readFileSync(new URL(name + "_model-weights_manifest.json", import.meta.url)),
    );
    net.loadFromWeightMap(
      tf.io.decodeWeights(
        bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length),
        manifest[0].weights,
      ),
    );
  }
  return bundle;
}

async function analyze(raw, options) {
  const end = 4 + raw.readUInt32LE(0);
  if (end > 4 + 1024 * 1024 || end > raw.length) throw Error("metadata");
  const result = {};
  const gps = options.has("place");
  const meta = await parse(raw.subarray(4, end), {
    gps,
    pick: gps
      ? ["DateTimeOriginal", "GPSLatitude", "GPSLongitude", "GPSLatitudeRef", "GPSLongitudeRef"]
      : ["DateTimeOriginal"],
  }).catch(() => undefined);
  if (meta?.DateTimeOriginal instanceof Date && Number.isFinite(meta.DateTimeOriginal.getTime()))
    result.taken = meta.DateTimeOriginal.getTime();
  if (gps && Math.abs(meta?.latitude) <= 90 && Math.abs(meta?.longitude) <= 180) {
    const { latitude: x, longitude: y } = meta;
    result.place =
      Math.abs(x).toFixed(1) +
      "°" +
      (x < 0 ? "S" : "N") +
      " " +
      Math.abs(y).toFixed(1) +
      "°" +
      (y < 0 ? "W" : "E");
  }
  const header = /^P6\s+(\d+)\s+(\d+)\s+255\s/.exec(raw.toString("ascii", end, end + 80));
  if (!header) throw Error("invalid ppm");
  const [width, height] = header.slice(1).map(Number);
  const pixels = raw.subarray(end + header[0].length);
  if (!width || !height || width > 1024 || height > 1024 || pixels.length !== width * height * 3)
    throw Error("invalid pixel count");
  if (options.has("scene")) result.scene = sceneOf(pixels, 3);
  if (options.has("people")) {
    const ssd = options.has("ssd");
    const { tf, detectAllFaces, TinyFaceDetectorOptions, SsdMobilenetv1Options } = await detector(ssd);
    // The networks live outside the scope. Dispose all per-image tensors before the next frame.
    tf.engine().startScope();
    try {
      const input = tf.tensor3d(new Uint8Array(pixels), [height, width, 3], "int32");
      const detections = await detectAllFaces(
        input,
        ssd ? new SsdMobilenetv1Options() : new TinyFaceDetectorOptions({ inputSize: 416 }),
      )
        .withFaceLandmarks(true)
        .withFaceDescriptors();
      const benchmark = options.has("benchmark");
      result.faces = detections
        .slice(0, benchmark ? 32 : 16)
        .flatMap((face) => {
          const marks = describeFace(face, pixels, width, height, 3);
          if (!benchmark || !marks.length) return marks;
          const { box } = face.detection;
          return [{ ...marks[0], box: [box.x / width, box.y / height, box.width / width, box.height / height] }];
        });
      if (benchmark) result.peakKiB = process.resourceUsage().maxRSS;
    } finally {
      tf.engine().endScope();
    }
  }
  return result;
}

if (process.argv[2] === "--serve") {
  const { serve } = await import("./frames.mjs");
  await serve(4 * 1024 * 1024 + 128, (raw, flags) => {
    if (!(flags & 14) || (flags & ~30) || ((flags & 16) && !(flags & 8))) throw Error("flags");
    const options = new Set();
    if (flags & 2) options.add("scene");
    if (flags & 4) options.add("place");
    if (flags & 8) options.add("people");
    if (flags & 16) options.add("ssd");
    return analyze(raw, options);
  });
} else {
  const options = new Set(process.argv.slice(2));
  const result = await analyze(readFileSync(0), options);
  if (options.has("benchmark")) writeFileSync(1, JSON.stringify(result));
  else process.stdout.write(JSON.stringify(result));
}
