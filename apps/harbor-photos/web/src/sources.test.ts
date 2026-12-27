import { expect, it, vi } from "vitest";
import { choose, load, mediaAccess, originalLimit } from "./sources";

it("uses the system consent dialog for background indexing", async () => {
  const selectDirectory = vi.fn().mockResolvedValue(null);
  expect(await choose({ selectDirectory } as unknown as Parameters<typeof choose>[0])).toBeNull();
  expect(selectDirectory).toHaveBeenCalledWith({ backgroundIndex: true });
});
it("does not treat lost authorization as an empty library", async () => {
  const request = vi.fn().mockResolvedValue({ status: 403, bodyText: "[]" });
  await expect(load({ request } as unknown as Parameters<typeof load>[0])).rejects.toThrow();
});

it("opens the same folder for renewed consent without requesting access implicitly", async () => {
  const selectDirectory = vi.fn().mockResolvedValue(null);
  const dialogs = { selectDirectory } as unknown as Parameters<typeof choose>[0];
  expect(await choose(dialogs, "/home/test/Pictures")).toBeNull();
  expect(selectDirectory).toHaveBeenCalledWith({
    backgroundIndex: true,
    initialPath: "/home/test/Pictures",
  });
});

it("distinguishes index-only PNGs from previews, missing grants and oversize files", () => {
  const path = "Screenshots/test.png";
  const index = { preview: false, media: false };
  const preview = { preview: true, media: false };
  const full = { preview: true, media: true };
  expect(mediaAccess(index, path, 364314)).toBe("restricted");
  expect(mediaAccess(undefined, path, 364314)).toBe("missing");
  expect(mediaAccess(preview, path, 364314)).toBe("preview");
  expect(mediaAccess(preview, path, 4194305)).toBe("restricted");
  expect(mediaAccess(preview, "clip.mp4", 364314)).toBe("restricted");
  expect(mediaAccess(full, path, 364314)).toBe("original");
  expect(mediaAccess(full, "clip.mp4", originalLimit)).toBe("original");
  expect(mediaAccess(full, path, originalLimit + 1)).toBe("oversize");
});

it("only extends video playback after explicit consent", () => {
  const source = { media: true, preview: true, largeVideo: true };
  expect(mediaAccess(source, "film.mp4", originalLimit + 1)).toBe("original");
  expect(mediaAccess(source, "photo.jpg", originalLimit + 1)).toBe("oversize");
  expect(mediaAccess({ ...source, largeVideo: false }, "film.mp4", originalLimit + 1)).toBe(
    "oversize",
  );
});
