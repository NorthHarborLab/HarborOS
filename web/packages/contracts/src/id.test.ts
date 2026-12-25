import { describe, expect, it } from "vitest";
import { isEntityId, isSnowflakeId } from "./id";

describe("entity identifier helpers", () => {
  it("accepts 64-bit numeric Snowflake ID strings and rejects malformed values", () => {
    expect(isSnowflakeId("1")).toBe(true);
    expect(isSnowflakeId("257324193587204097")).toBe(true);
    expect(isSnowflakeId("9223372036854775807")).toBe(true);
    expect(isSnowflakeId("12345678901234567890")).toBe(true);
    expect(isSnowflakeId("")).toBe(false);
    expect(isSnowflakeId("123456789012345678901")).toBe(false);
    expect(isSnowflakeId("-1")).toBe(false);
    expect(isSnowflakeId("71000000-0000-4000-8000-000000000001")).toBe(false);
    expect(isSnowflakeId("not-an-id")).toBe(false);
    expect(isSnowflakeId(12345)).toBe(false);
  });

  it("accepts only Snowflake IDs in isEntityId", () => {
    expect(isEntityId("257324193587204097")).toBe(true);
    expect(isEntityId("71000000-0000-4000-8000-000000000001")).toBe(false);
    expect(isEntityId("0199cdef-1234-7abc-9def-1234567890ab")).toBe(false);
    expect(isEntityId("../admin")).toBe(false);
    expect(isEntityId("not-a-guid")).toBe(false);
    expect(isEntityId(null)).toBe(false);
  });
});
