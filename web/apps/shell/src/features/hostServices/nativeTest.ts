import { expect, vi } from "vitest";
import { request } from "../auth/api";

export function reply(path: string, result: unknown, method = "GET", body?: object) {
  vi.mocked(request).mockImplementationOnce(async (url, init, parse) => {
    expect(url).toBe("/api/system/" + path);
    expect(init?.signal).toBeInstanceOf(AbortSignal);
    expect(init?.method).toBe(method);
    expect(init?.body ? JSON.parse(String(init.body)) : undefined).toEqual(body);
    return result === undefined ? undefined : parse!(JSON.stringify(result));
  });
}
