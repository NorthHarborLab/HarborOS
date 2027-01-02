import { sceneOf } from "./scene-colors.mjs";
export { sceneOf };
export interface Options {
  people: boolean;
  scene: boolean;
  place: boolean;
}

export function location(lat: number, lng: number) {
  if (!(Math.abs(lat) <= 90 && Math.abs(lng) <= 180)) return;
  return (
    Math.abs(lat).toFixed(1) +
    "°" +
    (lat < 0 ? "S" : "N") +
    " " +
    Math.abs(lng).toFixed(1) +
    "°" +
    (lng < 0 ? "W" : "E")
  );
}
export async function analyze(blob: Blob, options: Options) {
  const data: {
    detector?: string;
    revision?: number;
    scene?: string;
    faces?: { descriptor: number[]; crop: number[] }[];
    place?: string;
    taken?: number;
  } = {};
  const { parse } = await import("exifr");
  const meta = await parse(await blob.slice(0, 1024 * 1024).arrayBuffer(), {
    gps: options.place,
    pick: options.place
      ? ["DateTimeOriginal", "GPSLatitude", "GPSLongitude", "GPSLatitudeRef", "GPSLongitudeRef"]
      : ["DateTimeOriginal"],
  }).catch(() => undefined);
  if (meta?.DateTimeOriginal instanceof Date && Number.isFinite(meta.DateTimeOriginal.getTime()))
    data.taken = meta.DateTimeOriginal.getTime();
  if (options.place && typeof meta?.latitude === "number" && typeof meta.longitude === "number")
    data.place = location(meta.latitude, meta.longitude);
  if (options.scene || options.people) {
    const image = await createImageBitmap(blob);
    const canvas = document.createElement("canvas");
    const scale = Math.min(1, (options.people ? 1024 : 96) / Math.max(image.width, image.height));
    canvas.width = Math.max(1, Math.round(image.width * scale));
    canvas.height = Math.max(1, Math.round(image.height * scale));
    const ctx = canvas.getContext("2d", { willReadFrequently: true })!;
    ctx.drawImage(image, 0, 0, canvas.width, canvas.height);
    image.close();
    if (options.scene)
      data.scene = sceneOf(ctx.getImageData(0, 0, canvas.width, canvas.height).data);
    if (options.people) {
      const { request } = await import("./library");
      const model = JSON.parse(await request("/face-model"));
      data.detector = model.detector;
      data.revision = model.revision;
      data.faces = await (await import("./faces")).descriptors(canvas, model.detector === "ssd");
    }
  }
  return data;
}
