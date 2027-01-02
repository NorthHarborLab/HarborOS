import { expect, it } from "vitest";
import { animation, embeddedClip, findCompanion } from "./motion";
it("pairs same-stem photos only when a single movie is in the same source and folder", () => {
  const still = { source: "a", key: "x", path: "春节/IMG_99.HEIC", size: 25 };
  const clip = { ...still, key: "b", path: "春节/IMG_99.MoV" };
  const others = [
    { ...clip, source: "b" },
    { ...clip, path: "春节/img_99.MoV" },
    { ...clip, path: "IMG_99.MoV" },
  ];
  expect(findCompanion(still, others)).toBeUndefined();
  expect(findCompanion(still, [...others, clip])).toBe(clip);
  expect(
    findCompanion(still, [...others, clip, { ...clip, path: "春节/IMG_99.MP4" }]),
  ).toBeUndefined();
  expect(animation("foo.GIF")).toBeTruthy();
  expect(animation("foo.GIF.jpeg")).toBeFalsy();
});
it("extracts validated MP4 ranges only on original JPEGs with motion metadata", async () => {
  const ftyp = new Uint8Array([0, 0, 0, 16, 102, 116, 121, 112, 105, 115, 111, 109, 0, 0, 0, 0]);
  const jpeg = (metadata: string, clip: Uint8Array<ArrayBuffer> = ftyp) =>
    new Blob([new Uint8Array([255, 216]), metadata, new Uint8Array([255, 217]), clip]);
  for (const meta of [
    'GCamera:MicroVideoOffset="16"',
    '<Container:Item Item:Length="16" Item:Mime="video/mp4" Item:Semantic="MotionPhoto"/>',
  ]) {
    const video = await embeddedClip(jpeg(meta));
    expect(video?.type).toBe("video/mp4");
    expect(new Uint8Array(await video!.arrayBuffer())).toEqual(ftyp);
    expect(await embeddedClip(jpeg(meta, new Uint8Array(16)))).toBeUndefined();
    expect(await embeddedClip(jpeg(meta.replace("16", "65536")))).toBeUndefined();
  }
  expect(await embeddedClip(jpeg("Missing metadata"))).toBeUndefined();
});
