import { expect, it } from "vitest";
import { initialMediaPermissions, togglePermission } from "./mediaPermissions";

it("starts with no media permissions and never turns on a prerequisite implicitly", () => {
  const empty = initialMediaPermissions();
  expect(Object.values(empty)).toEqual([false, false, false, false]);
  for (const key of ["derive", "largeVideo", "allowPublish"] as const) {
    expect(togglePermission(empty, key)).toEqual(empty);
  }
  const preview = togglePermission(empty, "preview");
  expect(togglePermission(preview, "allowPublish")).toEqual(preview);
  expect(togglePermission(preview, "largeVideo")).toEqual({ ...preview, largeVideo: true });
});

it("revoking background processing clears link access but keeps large video independent", () => {
  const preview = togglePermission(initialMediaPermissions(), "preview");
  const withVideo = togglePermission(preview, "largeVideo");
  const processing = togglePermission(withVideo, "derive");
  const all = togglePermission(processing, "allowPublish");
  expect(Object.values(all)).toEqual([true, true, true, true]);
  const revoked = togglePermission(all, "derive");
  expect(revoked).toEqual(withVideo);
  expect(togglePermission(revoked, "derive")).toEqual(processing);
  expect(togglePermission(togglePermission(all, "preview"), "preview")).toEqual(preview);
});
