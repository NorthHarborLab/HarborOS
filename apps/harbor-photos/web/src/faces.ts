import { describeFace } from "./face-quality.mjs";
import {
  nets,
  tf,
  detectAllFaces,
  TinyFaceDetectorOptions,
  SsdMobilenetv1Options,
} from "@vladmandic/face-api";
import detector from "@vladmandic/face-api/model/tiny_face_detector_model.bin?inline&url";
import landmarks from "@vladmandic/face-api/model/face_landmark_68_tiny_model.bin?inline&url";
import recognition from "@vladmandic/face-api/model/face_recognition_model.bin?inline&url";
import detectorMap from "@vladmandic/face-api/model/tiny_face_detector_model-weights_manifest.json?raw";
import landmarkMap from "@vladmandic/face-api/model/face_landmark_68_tiny_model-weights_manifest.json?raw";
import recognitionMap from "@vladmandic/face-api/model/face_recognition_model-weights_manifest.json?raw";

function weights(data: string, manifest: string) {
  const raw = atob(data.slice(data.indexOf(",") + 1));
  const bytes = new Uint8Array(raw.length);
  for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
  return tf.io.decodeWeights(bytes.buffer, JSON.parse(manifest)[0].weights);
}
let ready = false,
  ssdReady = false;
export async function descriptors(canvas: HTMLCanvasElement, ssd = false) {
  if (!ready) {
    const runtime = tf as typeof tf & {
      setBackend(name: string): Promise<boolean>;
      ready(): Promise<void>;
    };
    if (!(await runtime.setBackend("cpu"))) throw new Error("cpu_unavailable");
    await runtime.ready();
    nets.tinyFaceDetector.loadFromWeightMap(weights(detector, detectorMap));
    nets.faceLandmark68TinyNet.loadFromWeightMap(weights(landmarks, landmarkMap));
    nets.faceRecognitionNet.loadFromWeightMap(weights(recognition, recognitionMap));
    ready = true;
  }
  if (ssd && !ssdReady) {
    const { default: data } =
      await import("@vladmandic/face-api/model/ssd_mobilenetv1_model.bin?inline&url");
    const { default: manifest } =
      await import("@vladmandic/face-api/model/ssd_mobilenetv1_model-weights_manifest.json?raw");
    nets.ssdMobilenetv1.loadFromWeightMap(weights(data, manifest));
    ssdReady = true;
  }
  const faces = await detectAllFaces(
    canvas,
    ssd ? new SsdMobilenetv1Options() : new TinyFaceDetectorOptions({ inputSize: 416 }),
  )
    .withFaceLandmarks(true)
    .withFaceDescriptors();
  if (!faces.length) return [];
  const pixels = canvas.getContext("2d")!.getImageData(0, 0, canvas.width, canvas.height).data;
  return faces
    .slice(0, 16)
    .flatMap((face) => describeFace(face, pixels, canvas.width, canvas.height, 4));
}
