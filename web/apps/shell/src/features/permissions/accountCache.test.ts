import { describe, expect, it, vi } from "vitest";
const request = vi.hoisted(() => vi.fn());
vi.mock("../auth/api", () => ({ request }));
import { createAccountPermissionCache } from "./accountCache";

describe("account-wide permission cache", () => {
  it("shares verification across windows and rejects responses from an invalidated version", async () => {
    const cache = createAccountPermissionCache();
    let finish: (value: { version: string }) => void = () => undefined;
    request.mockReturnValueOnce(
      new Promise((resolve) => {
        finish = resolve;
      }),
    );
    const first = cache.load("version"),
      second = cache.load("version");
    expect(request).toHaveBeenCalledTimes(1);
    finish({ version: "1" });
    await expect(first).resolves.toEqual({ version: "1" });
    await expect(second).resolves.toEqual({ version: "1" });
    await cache.load("version");
    expect(request).toHaveBeenCalledTimes(1);
    cache.clear();
    request.mockReturnValueOnce(
      new Promise((resolve) => {
        finish = resolve;
      }),
    );
    const stale = cache.load("version");
    cache.clear();
    finish({ version: "2" });
    await expect(stale).rejects.toMatchObject({ name: "AbortError" });
  });
});
