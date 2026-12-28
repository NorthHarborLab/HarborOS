export interface Options {
  people: boolean;
  scene: boolean;
  place: boolean;
}

export function sceneOf(data: Uint8ClampedArray) {
  let dark = 0,
    sky = 0,
    green = 0,
    warm = 0;
  for (let i = 0; i < data.length; i += 4) {
    const r = data[i]!,
      g = data[i + 1]!,
      b = data[i + 2]!;
    if (r + g * 2 + b < 260) dark++;
    if (b > 145 && b > r * 1.28 && b > g * 1.04 && i < data.length * 0.55) sky++;
    if (g > 75 && g > r * 1.16 && g > b * 1.18) green++;
    if (r > 160 && r > g * 1.25 && g > b * 1.12) warm++;
  }
  const n = data.length / 4;
  if (dark > n * 0.55) return "night";
  if (green > n * 0.25) return "green";
  if (sky > n * 0.18) return "sky";
  if (warm > n * 0.25) return "warm";
  return "other";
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
