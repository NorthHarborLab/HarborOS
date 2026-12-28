import { expect, it } from "vitest";
import { readCatalog } from "./model-catalog";

const models = ["tiny", "ssd", "landmark", "recognition", "privacy", "clip"].map((id) => ({
  id,
  status: id === "clip" ? "partial" : "verified",
  enabled: id === "ssd",
  available: id !== "clip",
  installed: id !== "clip",
  sizeBytes: 524288,
  offset: id === "clip" ? 131072 : 0,
  sha256: "ab".repeat(32),
  downloading: false,
}));
const catalog = { schemaVersion: 1, paused: true, models };
it("keeps device availability independent from selection, pause and partial download", () => {
  const value = readCatalog(JSON.stringify(catalog));
  expect(value.paused).toBe(true);
  expect(value.models[0]).toMatchObject({ enabled: false, available: true });
  expect(value.models[5]).toMatchObject({ installed: false, offset: 131072 });
});
it("rejects duplicate or inconsistent catalog entries", () => {
  for (const patch of [
    { id: "tiny" },
    { available: true },
    { installed: true },
    { offset: 999999 },
    { status: "unknown" },
    { sha256: "" },
  ]) {
    expect(() =>
      readCatalog(
        JSON.stringify({ ...catalog, models: [...models.slice(0, 5), { ...models[5], ...patch }] }),
      ),
    ).toThrow();
  }
});
