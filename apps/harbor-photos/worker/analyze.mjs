// Worker receives a length-prefixed metadata sample and a downscaled PPM on stdin.
// No file paths, account identifiers or SDK credentials enter the decoder.
import { readFileSync, writeFileSync } from "node:fs";
import { parse } from "./exif.mjs";
import { needsReview } from "./face-quality.mjs";
const raw = readFileSync(0);
const end = 4 + raw.readUInt32LE(0);
const options = new Set(process.argv.slice(2));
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
if (pixels.length !== width * height * 3) throw Error("invalid pixel count");
if (options.has("scene")) {
  let dark = 0,
    green = 0,
    sky = 0,
    warm = 0;
  for (let i = 0; i < pixels.length; i += 3) {
    const r = pixels[i],
      g = pixels[i + 1],
      b = pixels[i + 2];
    if (r + g * 2 + b < 260) dark++;
    if (b > 145 && b > r * 1.28 && b > g * 1.04 && i < pixels.length * 0.55) sky++;
    if (g > 75 && g > r * 1.16 && g > b * 1.04) green++;
    if (r > 160 && r > g * 1.25 && g > b * 1.12) warm++;
  }
  const n = width * height;
  result.scene =
    dark > n * 0.55
      ? "night"
      : green > n * 0.25
        ? "green"
        : sky > n * 0.18
          ? "sky"
          : warm > n * 0.25
            ? "warm"
            : "other";
}
if (options.has("people")) {
  const ssd = options.has("ssd");
  // Load the same self-contained CPU bundle as the browser, without a native TensorFlow addon.
  const runtime = process;
  globalThis.window = { document: {}, navigator: {} };
  globalThis.document = window.document;
  globalThis.process = undefined;
  const { env, tf, nets, detectAllFaces, TinyFaceDetectorOptions, SsdMobilenetv1Options } =
    await import("./face.mjs");
  globalThis.process = runtime;
  env.setEnv(env.createNodejsEnv());
  await tf.setBackend("cpu");
  await tf.ready();
  for (const [net, name] of [
    ssd ? [nets.ssdMobilenetv1, "ssd_mobilenetv1"] : [nets.tinyFaceDetector, "tiny_face_detector"],
    [nets.faceLandmark68TinyNet, "face_landmark_68_tiny"],
    [nets.faceRecognitionNet, "face_recognition"],
  ]) {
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
    .map(({ descriptor, detection: { box, score } }) => {
      const size = Math.min(width, height, Math.max(box.width, box.height) * 1.75);
      const x = Math.max(0, Math.min(width - size, box.x + (box.width - size) / 2));
      const y = Math.max(0, Math.min(height - size, box.y + (box.height - size) / 2));
      return {
        ...(benchmark
          ? { box: [box.x / width, box.y / height, box.width / width, box.height / height] }
          : {}),
        descriptor: Array.from(descriptor),
        review: needsReview({ box, score }, pixels, width, height, 3),
        crop: [x / width, y / height, size / width, size / height],
      };
    });
  if (benchmark) result.peakKiB = runtime.resourceUsage().maxRSS;
}
if (options.has("benchmark")) writeFileSync(1, JSON.stringify(result));
else process.stdout.write(JSON.stringify(result));
