import { describe, expect, it } from "vitest";
import { desktopPushApi, parsePushEvent, parsePushVersions } from "./api";

describe("desktopPushApi (HarborOS)", () => {
  it("returns a synthetic baseline versions snapshot", async () => {
    const controller = new AbortController();
    const versions = await desktopPushApi.versions(controller.signal);
    expect(versions.version).toBe(1);
    expect(versions.versions).toEqual([]);
  });

  it("validates event and version envelope shapes", () => {
    expect(
      parsePushEvent({ version: 1, eventId: "e1", cursor: "1", type: "heartbeat" }).eventId,
    ).toBe("e1");
    expect(() => parsePushEvent({ version: 2 })).toThrow();
    expect(parsePushVersions({ version: 1, cursor: "1", versions: [], resources: [] }).cursor).toBe(
      "1",
    );
    expect(() => parsePushVersions({ version: 1 })).toThrow();
  });
});
