import assert from "node:assert/strict";
import { test } from "node:test";
import { validate, score, rankReport, summary } from "./semantic.mjs";

test("Recall@10 counts all annotations even if more than ten are relevant", () => {
  const images = Array.from({ length: 12 }, (_, i) => ({ id: String(i), vector: [i] }));
  const all = images.map((i) => i.id);
  const a = score(images, [1], all);
  assert.equal(score(images, [1], ["0"]).firstPositiveRank, 12);
  assert.equal(a.correct, 10);
  assert.equal(a.recall, 10 / 12);
  assert.equal(score(images, [1], ["0", "2"]).recall, 0.5);
  assert.equal(score(images, [1], ["0", "1"]).recall, 0);
});
test("ties are reproducible and a text query can have more than one correct result", () => {
  const images = Array.from({ length: 11 }, (_, i) => ({ id: String(i), vector: [1] }));
  assert.deepEqual(score(images, [1], ["0", "1", "10"]), {
    correct: 2,
    recall: 2 / 3,
    firstPositiveRank: 1,
    firstImage: 1,
  });
});
test("validate all labels before starting the inference worker", () => {
  const sample = {
    version: 1,
    images: [{ id: "a", file: "a.jpg" }],
    queries: [{ text: "橙子", relevant: ["a"] }],
  };
  validate(sample);
  for (const relevant of [[], ["a", "a"], ["unknown"]]) {
    assert.throws(() => validate({ ...sample, queries: [{ text: "橙子", relevant }] }));
  }
  assert.throws(() => validate({ ...sample, images: [...sample.images, ...sample.images] }));
  assert.throws(() => validate({ ...sample, images: [{ id: "a", file: "../a.jpg" }] }));
  assert.throws(() => validate({ ...sample, queries: [...sample.queries, ...sample.queries] }));
});

test("time and positive rank percentiles use one-based nearest ranks", () => {
  const times = Array.from({ length: 20 }, (_, index) => 20 - index);
  assert.deepEqual(summary(times), { meanMs: 10.5, p50Ms: 10, p95Ms: 19 });
  const ranks = times.map((n) => ({
    firstPositiveRank: n,
    correct: n <= 10 ? 1 : 0,
    firstImage: 21 - n,
  }));
  const stats = rankReport(ranks);
  assert.equal(stats.p50, 10);
  assert.equal(stats.p95, 19);
  assert.equal(stats.top1, 1);
  assert.equal(stats.worst, 20);
  assert.equal(stats.misses.length, 10);
  assert.deepEqual(stats.misses[0], { query: 1, rank: 20, firstImage: 1 });
});
