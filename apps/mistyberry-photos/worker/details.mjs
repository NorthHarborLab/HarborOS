// Only the bounded EXIF prefix and an optional downsampled PPM enter this worker.
import { readFileSync } from "node:fs";
import { parse } from "./exif.mjs";
const input = readFileSync(0);
const end = 4 + input.readUInt32LE(0);
const result = {};
if (process.argv.includes("metadata")) {
  const meta = await parse(input.subarray(4, end), {
    gps: false,
    pick: ["Make", "Model", "LensModel", "DateTimeOriginal", "OffsetTimeOriginal"],
  }).catch(() => undefined);
  const clean = value => typeof value === "string" ? value.replace(/\p{C}/gu,"").trim().slice(0,128) : "";
  result.camera = [clean(meta?.Make), clean(meta?.Model)].filter(Boolean).join(" ") || null;
  result.lens = clean(meta?.LensModel) || null;
  if (meta?.DateTimeOriginal instanceof Date && Number.isFinite(meta.DateTimeOriginal.getTime())) {
    const date = meta.DateTimeOriginal;
    const offset = clean(meta.OffsetTimeOriginal);
    if (/^[+-](?:0\d|1[0-4]):[0-5]\d$/.test(offset)) {
      result.zone = offset;
      result.taken = Date.parse(date.toISOString().slice(0,-1) + offset);
    } else result.taken = date.getTime();
  }
}
if (process.argv.includes("visual")) {
  const header = /^P6\s+(\d+)\s+(\d+)\s+255\s/.exec(input.subarray(end,end+64).toString("ascii"));
  if (!header) throw Error("expected ppm");
  const width = Number(header[1]), height = Number(header[2]);
  const data = input.subarray(end+header[0].length);
  if (!width || !height || data.length !== width*height*3) throw Error("bad ppm");
  // 8x8 horizontal luminance gradients + average RGB. No source pixels leave the worker.
  const sums = [0,0,0];
  for (let i=0;i<data.length;i++) sums[i%3]+=data[i];
  let bits=0n;
  for (let y=0;y<8;y++) {
    let prev;
    for (let x=0;x<9;x++) {
      const i=(Math.floor((y+.5)*height/8)*width+Math.floor((x+.5)*width/9))*3;
      const lum=data[i]+data[i+1]*2+data[i+2];
      if(x) bits=(bits<<1n) | BigInt(lum>prev);
      prev=lum;
    }
  }
  result.visual=bits.toString(16).padStart(16,"0")+sums.map(n=>Math.round(n/(width*height)).toString(16).padStart(2,"0")).join("");
}
process.stdout.write(JSON.stringify(result));
