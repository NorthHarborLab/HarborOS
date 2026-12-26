import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { useMediaContent } from "./mediaContent";

const createObjectURL = vi.fn<(blob: Blob) => string>();
const revokeObjectURL = vi.fn<(url: string) => void>();

beforeEach(() => {
  createObjectURL.mockReset();
  revokeObjectURL.mockReset();
  vi.stubGlobal("URL", { createObjectURL, revokeObjectURL });
});

afterEach(() => vi.unstubAllGlobals());

it("creates a playable blob URL and revokes it before retry and disposal", async () => {
  createObjectURL.mockReturnValueOnce("blob:first").mockReturnValueOnce("blob:second");
  const loader = vi
    .fn()
    .mockResolvedValueOnce({
      bytes: Uint8Array.from([0, 1, 2, 3]).buffer,
      contentType: "video/mp4",
      fileName: "first.mp4",
    })
    .mockResolvedValueOnce({
      bytes: Uint8Array.from([4, 5]).buffer,
      contentType: "video/mp4",
      fileName: "second.mp4",
    });
  const content = useMediaContent(loader, () => "加载失败");

  await content.load("task-one", 2);
  expect(loader).toHaveBeenCalledWith("task-one", 2);
  expect(createObjectURL).toHaveBeenCalledWith(expect.any(Blob));
  expect(createObjectURL.mock.calls[0]?.[0]).toMatchObject({ size: 4, type: "video/mp4" });
  expect(content.objectUrl.value).toBe("blob:first");
  expect(content.fileName.value).toBe("first.mp4");

  await content.load("task-one", 2);
  expect(revokeObjectURL).toHaveBeenCalledWith("blob:first");
  expect(content.objectUrl.value).toBe("blob:second");

  content.dispose();
  expect(revokeObjectURL).toHaveBeenCalledWith("blob:second");
  expect(content.objectUrl.value).toBe("");
});

it("ignores a stale content response after the selected output changes", async () => {
  let resolveFirst!: (value: { bytes: ArrayBuffer; contentType: string; fileName: string }) => void;
  const first = new Promise<{ bytes: ArrayBuffer; contentType: string; fileName: string }>(
    (resolve) => {
      resolveFirst = resolve;
    },
  );
  createObjectURL.mockReturnValue("blob:current");
  const loader = vi
    .fn()
    .mockReturnValueOnce(first)
    .mockResolvedValueOnce({
      bytes: Uint8Array.from([8]).buffer,
      contentType: "video/mp4",
      fileName: "current.mp4",
    });
  const content = useMediaContent(loader, () => "加载失败");

  const staleLoad = content.load("task-old", 0);
  await content.load("task-current", 1);
  resolveFirst({
    bytes: Uint8Array.from([9]).buffer,
    contentType: "video/mp4",
    fileName: "stale.mp4",
  });
  await staleLoad;

  expect(content.objectUrl.value).toBe("blob:current");
  expect(content.fileName.value).toBe("current.mp4");
  expect(createObjectURL).toHaveBeenCalledTimes(1);
});

it("keeps a failed load retryable without leaving an object URL", async () => {
  const content = useMediaContent(
    vi.fn().mockRejectedValue(new Error("媒体内容超过读取上限")),
    (reason) => (reason instanceof Error ? reason.message : "加载失败"),
  );

  await content.load("task-one", 0);

  expect(content.loading.value).toBe(false);
  expect(content.error.value).toBe("媒体内容超过读取上限");
  expect(content.objectUrl.value).toBe("");
  expect(createObjectURL).not.toHaveBeenCalled();
});

it("preserves an image content type when creating its local preview blob", async () => {
  createObjectURL.mockReturnValue("blob:image");
  const content = useMediaContent(
    vi.fn().mockResolvedValue({
      bytes: Uint8Array.from([137, 80, 78, 71]).buffer,
      contentType: "image/png",
      fileName: "generated.png",
    }),
    () => "加载失败",
  );

  await content.load("image-task", 0);

  expect(createObjectURL.mock.calls[0]?.[0]).toMatchObject({ size: 4, type: "image/png" });
  expect(content.objectUrl.value).toBe("blob:image");
  expect(content.fileName.value).toBe("generated.png");
});
