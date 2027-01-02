import { describe, expect, it } from "vitest";
import { pbkdf2Sha256, pbkdf2Sha256Sync, sha256BytesSync, sha256Hex } from "./hash";

const encoder = new TextEncoder();

describe("HTTP-safe hash and PBKDF2 fallbacks", () => {
  it("matches WebCrypto SHA-256 digest across empty and multi-block inputs", async () => {
    for (const text of ["", "abc", "mistyberry-workbench-lan-http-test".repeat(12)]) {
      const data = encoder.encode(text);
      const webHex = Array.from(
        new Uint8Array(await crypto.subtle.digest("SHA-256", data)),
        (byte) => byte.toString(16).padStart(2, "0"),
      ).join("");
      const syncHex = Array.from(sha256BytesSync(data), (byte) =>
        byte.toString(16).padStart(2, "0"),
      ).join("");
      expect(syncHex).toBe(webHex);
      expect(await sha256Hex(data)).toBe(webHex);
    }
  });

  it("matches WebCrypto PBKDF2-HMAC-SHA256 output byte-for-byte", async () => {
    const password = encoder.encode("screen-lock-passphrase");
    const salt = encoder.encode("salt-16-bytes!!!");
    const expected = await pbkdf2Sha256(password, salt, 1000, 32);
    const fallback = pbkdf2Sha256Sync(password, salt, 1000, 32);
    expect(fallback).toEqual(expected);
  });
});
