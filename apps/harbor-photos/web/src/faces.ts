import { nets, tf, detectAllFaces, TinyFaceDetectorOptions } from "@vladmandic/face-api";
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
let ready = false;
export async function descriptors(canvas: HTMLCanvasElement) {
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
  const faces = await detectAllFaces(canvas, new TinyFaceDetectorOptions({ inputSize: 416 }))
    .withFaceLandmarks(true)
    .withFaceDescriptors();
  return faces.slice(0, 16).map(({ descriptor, detection: { box } }) => {
    const { width, height } = canvas;
    const size = Math.min(width, height, Math.max(box.width, box.height) * 1.75);
    const x = Math.max(0, Math.min(width - size, box.x + (box.width - size) / 2));
    const y = Math.max(0, Math.min(height - size, box.y + (box.height - size) / 2));
    return {
      descriptor: Array.from(descriptor),
      crop: [x / width, y / height, size / width, size / height],
    };
  });
}
