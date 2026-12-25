import { describe, expect, it } from "vitest";
import { encodeDesktopBootstrap, readDesktopBootstrap } from "./bootstrap";
describe("desktop bootstrap", () => {
  it("round trips a token-free bootstrap", () => {
    const value = {
      hostOrigin: "https://shell.example",
      instanceId: "i",
      sessionId: "s",
      generation: 3,
    };
    expect(readDesktopBootstrap(`#desktop=${encodeDesktopBootstrap(value)}`)).toEqual(value);
  });
  it("rejects origins containing a path", () => {
    const encoded = encodeDesktopBootstrap({
      hostOrigin: "https://shell.example/path",
      instanceId: "i",
      sessionId: "s",
      generation: 1,
    });
    expect(() => readDesktopBootstrap(`#desktop=${encoded}`)).toThrow("Invalid desktop bootstrap");
  });
});
