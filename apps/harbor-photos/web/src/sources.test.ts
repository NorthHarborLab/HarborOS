import { expect, it, vi } from "vitest";
import { choose, load } from "./sources";

it("uses the system consent dialog for background indexing", async () => {
  const selectDirectory = vi.fn().mockResolvedValue(null);
  expect(await choose({ selectDirectory } as unknown as Parameters<typeof choose>[0])).toBeNull();
  expect(selectDirectory).toHaveBeenCalledWith({ backgroundIndex: true });
});
it("does not treat lost authorization as an empty library", async () => {
  const request = vi.fn().mockResolvedValue({ status: 403, bodyText: "[]" });
  await expect(load({ request } as unknown as Parameters<typeof load>[0])).rejects.toThrow();
});
