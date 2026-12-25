export const SNOWFLAKE_ID_PATTERN = /^\d{1,20}$/;

/** Checks whether a value is a 64-bit numeric Snowflake ID string. */
export function isSnowflakeId(value: unknown): value is string {
  return typeof value === "string" && SNOWFLAKE_ID_PATTERN.test(value);
}

/** Checks whether a value is a backend entity ID (64-bit Snowflake ID string). */
export function isEntityId(value: unknown): value is string {
  return isSnowflakeId(value);
}
