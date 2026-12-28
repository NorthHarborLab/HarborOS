import { test } from "node:test";
import assert from "node:assert/strict";
import { evaluate } from "./faces.mjs";
import { needsReview, describeFace } from "../web/src/face-quality.mjs";

const box = [0.1, 0.1, 0.2, 0.2],
  other = [0.7, 0.4, 0.2, 0.2];
const face = (value, coords = box) => ({ box: coords, descriptor: [value, ...Array(127).fill(0)] });
function fixture() {
  return {
    version: 1,
    images: ["A", "A", "B", "A", "C"].map((person, index) => ({
      id: String(index),
      faces: [{ person, box }],
    })),
    runs: [
      {
        name: "fixture",
        elapsedMs: 2000,
        peakKiB: 8192,
        images: [
          { id: "0", faces: [face(0)] },
          { id: "1", faces: [face(0.1), face(2, other)] },
          { id: "2", faces: [face(0.2)] },
          { id: "3", faces: [face(1)] },
          { id: "4", faces: [] },
        ],
      },
    ],
  };
}
test("counts misses, false detections, merges and splits separately", () => {
  const [report] = evaluate(fixture());
  const row = report.rows.find((r) => r.mode === "multi" && r.limit === 16 && r.threshold === 0.48);
  assert.equal(row.missed, 1);
  assert.equal(row.falseDetections, 1);
  assert.equal(row.detectionPrecision, 0.8);
  assert.equal(row.detectionRecall, 0.8);
  assert.equal(row.falseMergePairs, 2);
  assert.equal(row.falseSplitPairs, 2);
  assert.equal(row.pairPrecision, 0.333333);
  assert.equal(row.pairRecall, 0.333333);
  assert.equal(report.imagesPerSecond, 2.5);
  assert.equal(report.workerPeakMiB, 8);
  assert.ok(!JSON.stringify(report).includes("descriptor"));
});
test("a threshold or detection limit change alters results, empty denominators remain null", () => {
  const data = fixture();
  data.runs[0].images[1].faces = [face(0.45), ...Array(8).fill(face(2, other))];
  const [report] = evaluate(data);
  const current = report.rows.filter((r) => r.mode === "multi");
  assert.notEqual(
    current.find((r) => r.threshold === 0.4).falseSplitPairs,
    current.find((r) => r.threshold === 0.48).falseSplitPairs,
  );
  assert.notEqual(
    current.find((r) => r.limit === 8).detected,
    current.find((r) => r.limit === 16).detected,
  );
  data.runs[0].images.forEach((i) => (i.faces = []));
  const zero = evaluate(data)[0].rows[0];
  assert.equal(zero.pairPrecision, null);
  assert.equal(zero.detectionRecall, 0);
  data.runs[0].images.pop();
  assert.throws(() => evaluate(data));
});
test("foreground RGBA and background RGB use the same low-detail and small-face gate", () => {
  const detection = { score: 0.86, box: { x: 2, y: 2, width: 48, height: 48 } };
  for (const channels of [3, 4]) {
    const pixels = new Uint8Array(64 * 64 * channels);
    assert.equal(needsReview(detection, pixels, 64, 64, channels), true);
    for (let i = 0; i < pixels.length; i += channels * 2) pixels[i] = 255;
    assert.equal(needsReview(detection, pixels, 64, 64, channels), false);
    assert.equal(needsReview({ ...detection, score: 0.2 }, pixels, 64, 64, channels), true);
    assert.equal(
      needsReview({ ...detection, box: { ...detection.box, width: 24 } }, pixels, 64, 64, channels),
      true,
    );
  }
});

test("same landmark geometry and crop for CPU worker and browser", () => {
  const detection = { score: 0.9, box: {x:5,y:8,width:48,height:48} };
  const positions = Array.from({length:68}, () => ({x:30,y:30}));
  positions[36]={x:15,y:21}; positions[45]={x:41,y:21}; positions[30]={x:28,y:31}; positions[57]={x:28,y:40};
  const input = {detection, landmarks:{positions}, descriptor:Array(128).fill(0)};
  const assess=(channels) => {
    const pixels = new Uint8Array(96*64*channels);
    for(let i=0; i<pixels.length;i+=2*channels) pixels[i]=255;
    return describeFace(input,pixels,96,64,channels);
  };
  const [mark]=assess(3);
  assert.deepEqual(mark,assess(4)[0]);
  assert.equal(mark.review,false);
  assert.ok(mark.quality>0 && mark.quality<=100);
  assert.deepEqual(mark.crop,[0,0,64/96,1]);
  positions[30].x=45;
  assert.equal(assess(3)[0].review,true);
  positions[30].x=NaN;
  assert.equal(assess(3)[0].review,true);
  detection.box.x=-100;
  assert.deepEqual(assess(3),[]);
});
test("review and one-off sightings are reported separately without hiding detector failures", () => {
  const input=fixture();
  input.runs[0].images[2].faces[0].review=true;
  const row=evaluate(input)[0].rows.find(x=>x.mode==="multi" && x.limit===16 && x.threshold===0.48);
  assert.equal(row.review,1);
  assert.equal(row.single,2);
  assert.equal(row.publishedPeople,1);
  assert.equal(row.publishedFaces,2);
  assert.equal(row.review+row.single+row.publishedFaces,row.detected);
  assert.equal(row.falseDetections,1);
});
