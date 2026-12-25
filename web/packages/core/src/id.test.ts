import { describe, expect, it } from "vitest";
import { createFallbackUuid, createSnowflakeId, createSnowflakeIdGenerator } from "./id";

const MAX_INT64 = 9223372036854775807n;
const BASE_TIME_MS = Date.UTC(2025, 0, 1);
const WORKER_SHIFT = 6n;
const TIMESTAMP_SHIFT = 12n;
const FIELD_MASK = 63n;

function unpack(id: string): { tick: bigint; workerId: bigint; seq: bigint; value: bigint } {
  const value = BigInt(id);
  return {
    tick: value >> TIMESTAMP_SHIFT,
    workerId: (value >> WORKER_SHIFT) & FIELD_MASK,
    seq: value & FIELD_MASK,
    value,
  };
}

describe("client identifiers", () => {
  it("generates unique strictly increasing 64-bit decimal Snowflake IDs", () => {
    const seen = new Set<string>();
    let previous = 0n;
    for (let index = 0; index < 5000; index += 1) {
      const id = createSnowflakeId();
      expect(id).toMatch(/^\d{1,19}$/u);
      const numeric = BigInt(id);
      expect(numeric).toBeGreaterThan(0n);
      expect(numeric).toBeGreaterThan(previous);
      expect(numeric).toBeLessThanOrEqual(MAX_INT64);
      expect(seen.has(id)).toBe(false);
      seen.add(id);
      previous = numeric;
    }
  });

  it("drifts forward during a same-ms burst (> 500 IDs) and recovers to normal wall clock", () => {
    let clock = BASE_TIME_MS + 1000;
    const generator = createSnowflakeIdGenerator({ workerId: 7, now: () => clock });
    const seen = new Set<string>();
    let previous = 0n;

    // 6-bit sequence with MIN_SEQ=5 yields 59 IDs/ms, so 600 IDs drift ~10ms forward.
    for (let index = 0; index < 600; index += 1) {
      const id = generator.nextId();
      const parts = unpack(id);
      expect(parts.value).toBeGreaterThan(previous);
      expect(parts.value).toBeLessThanOrEqual(MAX_INT64);
      expect(parts.workerId).toBe(7n);
      expect(parts.seq).toBeGreaterThanOrEqual(5n);
      expect(parts.seq).toBeLessThanOrEqual(63n);
      expect(seen.has(id)).toBe(false);
      seen.add(id);
      previous = parts.value;
    }

    const driftedParts = unpack(previous.toString(10));
    expect(driftedParts.tick).toBeGreaterThan(1000n);

    // Advance wall clock past the drifted tick to confirm recovery into normal mode.
    clock = BASE_TIME_MS + Number(driftedParts.tick) + 25;
    const recovered = unpack(generator.nextId());
    expect(recovered.tick).toBe(BigInt(clock - BASE_TIME_MS));
    expect(recovered.workerId).toBe(7n);
    expect(recovered.seq).toBe(5n);
    expect(recovered.value).toBeGreaterThan(previous);
  });

  it("caps over-cost burst drift at topOverCostCount without losing uniqueness", () => {
    let clock = BASE_TIME_MS + 500;
    const generator = createSnowflakeIdGenerator({
      workerId: 63,
      topOverCostCount: 3,
      now: () => clock,
    });

    const seen = new Set<string>();
    let previous = 0n;
    // Normal ms (59) + 3 drifted ms (177) + next term rollover (10) = 246 IDs.
    for (let index = 0; index < 246; index += 1) {
      const id = generator.nextId();
      const parts = unpack(id);
      expect(parts.value).toBeGreaterThan(previous);
      expect(parts.value).toBeLessThanOrEqual(MAX_INT64);
      expect(parts.workerId).toBe(63n);
      expect(seen.has(id)).toBe(false);
      seen.add(id);
      previous = parts.value;
    }

    const afterTerm = unpack(previous.toString(10));
    expect(afterTerm.tick).toBe(504n);

    clock = BASE_TIME_MS + 600;
    const recovered = unpack(generator.nextId());
    expect(recovered.tick).toBe(600n);
    expect(recovered.seq).toBe(5n);
  });

  it("allocates unique IDs in reserved turn-back slots 1..4 on clock rollback", () => {
    let clock = BASE_TIME_MS + 2000;
    const generator = createSnowflakeIdGenerator({ workerId: 3, now: () => clock });
    const seen = new Set<string>();
    const observedSlots: bigint[] = [];

    for (let episode = 1; episode <= 5; episode += 1) {
      clock = BASE_TIME_MS + 2000 + episode * 10;
      const normalId = generator.nextId();
      const normal = unpack(normalId);
      expect(normal.seq).toBe(5n);
      expect(seen.has(normalId)).toBe(false);
      seen.add(normalId);

      // Simulate clock rollback behind lastTimeTick.
      clock -= 5;
      const firstRollbackId = generator.nextId();
      const secondRollbackId = generator.nextId();
      const firstRollback = unpack(firstRollbackId);
      const secondRollback = unpack(secondRollbackId);

      expect(firstRollback.seq).toBeGreaterThanOrEqual(1n);
      expect(firstRollback.seq).toBeLessThanOrEqual(4n);
      expect(secondRollback.seq).toBe(firstRollback.seq);
      expect(secondRollback.tick).toBe(firstRollback.tick - 1n);
      expect(firstRollback.value).toBeGreaterThan(0n);
      expect(firstRollback.value).toBeLessThanOrEqual(MAX_INT64);
      expect(secondRollback.value).toBeGreaterThan(0n);
      expect(secondRollback.value).toBeLessThanOrEqual(MAX_INT64);
      expect(seen.has(firstRollbackId)).toBe(false);
      expect(seen.has(secondRollbackId)).toBe(false);
      seen.add(firstRollbackId);
      seen.add(secondRollbackId);
      observedSlots.push(firstRollback.seq);
    }

    expect(observedSlots).toEqual([1n, 2n, 3n, 4n, 1n]);
  });

  it("keeps IDs strictly positive at the exact epoch with workerId 0 and validates options", () => {
    let clock = BASE_TIME_MS;
    const generator = createSnowflakeIdGenerator({ workerId: 0, now: () => clock });
    const first = unpack(generator.nextId());
    expect(first.tick).toBe(0n);
    expect(first.workerId).toBe(0n);
    expect(first.seq).toBe(5n);
    expect(first.value).toBe(5n);

    // Rollback before epoch clamps cleanly without throwing.
    clock = BASE_TIME_MS - 100;
    const clamped = unpack(generator.nextId());
    expect(clamped.value).toBeGreaterThan(first.value);
    expect(clamped.value).toBeLessThanOrEqual(MAX_INT64);

    expect(() => createSnowflakeIdGenerator({ workerId: -1 })).toThrow(RangeError);
    expect(() => createSnowflakeIdGenerator({ workerId: 64 })).toThrow(RangeError);
    expect(() => createSnowflakeIdGenerator({ topOverCostCount: 0 })).toThrow(RangeError);
  });

  it("falls back to forward drift when turn-back hits epoch boundary across all 4 slots", () => {
    let clock = BASE_TIME_MS + 1;
    const generator = createSnowflakeIdGenerator({ workerId: 0, now: () => clock });
    const seen = new Set<string>();
    seen.add(generator.nextId()); // tick 1, seq 5

    clock = BASE_TIME_MS;
    for (let index = 0; index < 10; index += 1) {
      const id = generator.nextId();
      const parts = unpack(id);
      expect(parts.value).toBeGreaterThan(0n);
      expect(parts.value).toBeLessThanOrEqual(MAX_INT64);
      expect(seen.has(id)).toBe(false);
      seen.add(id);
    }
  });

  it("generates valid RFC 4122 v4 UUIDs via fallback helper", () => {
    const uuid = createFallbackUuid();
    expect(uuid).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i);
  });
});
