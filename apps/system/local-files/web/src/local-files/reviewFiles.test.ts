import { describe, it, expect } from "vitest";
import { parseReview } from "./reviewFiles";
const file = { source: "1".repeat(32), key: "9".repeat(64) };
const task = { action: "trash", library: "photos", provider: "harbor-photos", files: [file] };

describe("Files review", () => {
  it("keeps only version references and the requested operation", () => {
    expect(
      parseReview({
        ...task,
        files: [{ ...file, path: "/private" }],
        destination: "/untrusted",
        sudo: true,
        permanent: true,
        confirmedPaths: ["/untrusted"],
      }),
    ).toEqual(task);
  });
  it("rejects malformed, unsafe or unbounded changes", () => {
    for (const input of [
      { action: "purge" },
      { action: "restore" },
      { library: "../" },
      { files: [] },
      { files: [{ source: "bad", key: file.key }] },
      { files: Array(101).fill(file) },
    ])
      expect(parseReview({ ...task, ...input })).toBeNull();
  });
  it("only opens trash for restore with no paths", () => {
    const restore = { ...task, action: "restore", files: [] };
    expect(parseReview(restore)).toEqual(restore);
  });
});
