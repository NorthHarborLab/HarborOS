const SNOWFLAKE_EPOCH_MS = BigInt(Date.UTC(2025, 0, 1));
const WORKER_BITS = 6n;
const SEQ_BITS = 6n;
const MAX_WORKER_ID = (1n << WORKER_BITS) - 1n;
const MAX_SEQ = (1n << SEQ_BITS) - 1n;
const MIN_SEQ = 5n;
const MAX_TURN_BACK_SEQ = MIN_SEQ - 1n;
const TOP_OVER_COST_COUNT = 2000;
const WORKER_SHIFT = SEQ_BITS;
const TIMESTAMP_SHIFT = WORKER_BITS + SEQ_BITS;
const MAX_INT64 = 9223372036854775807n;
const MAX_ELAPSED_MS = MAX_INT64 >> TIMESTAMP_SHIFT;

/** Options for creating a self-contained Yitter Snowflake Drift ID generator. */
export interface SnowflakeIdGeneratorOptions {
  baseTimeMs?: number | bigint;
  workerId?: number | bigint;
  topOverCostCount?: number;
  now?: () => number;
}

/** Stateful Yitter Snowflake Drift ID generator producing decimal signed Int64 strings. */
export interface SnowflakeIdGenerator {
  readonly workerId: bigint;
  nextId: () => string;
}

function randomBytes(length: number): Uint8Array {
  const bytes = new Uint8Array(length);
  if (typeof globalThis.crypto?.getRandomValues === "function") {
    globalThis.crypto.getRandomValues(bytes);
    return bytes;
  }
  for (let index = 0; index < length; index += 1) {
    bytes[index] = Math.floor(Math.random() * 256);
  }
  return bytes;
}

function resolveWorkerId(value: number | bigint | undefined): bigint {
  if (value === undefined) {
    return BigInt(randomBytes(1)[0]!) & MAX_WORKER_ID;
  }
  if (typeof value === "number" && !Number.isInteger(value)) {
    throw new RangeError(`Snowflake workerId must be an integer between 0 and ${MAX_WORKER_ID}`);
  }
  const workerId = BigInt(value);
  if (workerId < 0n || workerId > MAX_WORKER_ID) {
    throw new RangeError(`Snowflake workerId must be between 0 and ${MAX_WORKER_ID}`);
  }
  return workerId;
}

function resolveBaseTimeMs(value: number | bigint | undefined): bigint {
  if (value === undefined) return SNOWFLAKE_EPOCH_MS;
  if (typeof value === "number" && !Number.isInteger(value)) {
    throw new RangeError("Snowflake baseTimeMs must be an integer millisecond timestamp");
  }
  return BigInt(value);
}

function resolveTopOverCostCount(value: number | undefined): number {
  if (value === undefined) return TOP_OVER_COST_COUNT;
  if (!Number.isSafeInteger(value) || value < 1) {
    throw new RangeError("Snowflake topOverCostCount must be a positive safe integer");
  }
  return value;
}

function calcId(timeTick: bigint, workerId: bigint, seq: bigint): string {
  if (timeTick < 0n || timeTick > MAX_ELAPSED_MS) {
    throw new RangeError("Snowflake timestamp exceeded signed Int64 range");
  }
  const value = (timeTick << TIMESTAMP_SHIFT) | (workerId << WORKER_SHIFT) | seq;
  if (value <= 0n || value > MAX_INT64) {
    throw new RangeError("Snowflake ID must fit within positive signed Int64 range");
  }
  return value.toString(10);
}

/**
 * Creates a self-implemented Yitter Snowflake Drift (Method 1) generator using the backend
 * default layout (6-bit workerId, 6-bit sequence, reserved turn-back slots 1..4).
 */
export function createSnowflakeIdGenerator(
  options: SnowflakeIdGeneratorOptions = {},
): SnowflakeIdGenerator {
  const baseTimeMs = resolveBaseTimeMs(options.baseTimeMs);
  const workerId = resolveWorkerId(options.workerId);
  const topOverCostCount = resolveTopOverCostCount(options.topOverCostCount);
  const now = options.now ?? (() => Date.now());

  let lastTimeTick = 0n;
  let currentSeq = MIN_SEQ;
  let isOverCost = false;
  let overCostCountInOneTerm = 0;
  let inTurnBack = false;
  let turnBackTimeTick = 0n;
  let turnBackIndex = 0n;
  let turnBackSlotsUsed = 0n;

  function getCurrentTimeTick(): bigint {
    const current = BigInt(now());
    return current < baseTimeMs ? 0n : current - baseTimeMs;
  }

  function resetToNormalTick(timeTick: bigint): string {
    isOverCost = false;
    overCostCountInOneTerm = 0;
    inTurnBack = false;
    turnBackSlotsUsed = 0n;
    lastTimeTick = timeTick;
    currentSeq = MIN_SEQ;
    const id = calcId(lastTimeTick, workerId, currentSeq);
    currentSeq += 1n;
    return id;
  }

  function enterOverCostDrift(): string {
    isOverCost = true;
    overCostCountInOneTerm = 1;
    inTurnBack = false;
    turnBackSlotsUsed = 0n;
    lastTimeTick += 1n;
    currentSeq = MIN_SEQ;
    const id = calcId(lastTimeTick, workerId, currentSeq);
    currentSeq += 1n;
    return id;
  }

  function nextTurnBackId(): string {
    if (!inTurnBack) {
      inTurnBack = true;
      turnBackSlotsUsed = 1n;
      turnBackTimeTick = lastTimeTick - 1n;
      turnBackIndex = (turnBackIndex % MAX_TURN_BACK_SEQ) + 1n;
    } else if (turnBackTimeTick < 0n) {
      if (turnBackSlotsUsed < MAX_TURN_BACK_SEQ) {
        turnBackSlotsUsed += 1n;
        turnBackTimeTick = lastTimeTick - 1n;
        turnBackIndex = (turnBackIndex % MAX_TURN_BACK_SEQ) + 1n;
      } else {
        // Exhausted all 4 turn-back slots down to the epoch boundary; fall back to forward drift.
        return enterOverCostDrift();
      }
    }

    const id = calcId(turnBackTimeTick, workerId, turnBackIndex);
    turnBackTimeTick -= 1n;
    return id;
  }

  function nextOverCostId(): string {
    const currentTimeTick = getCurrentTimeTick();
    if (currentTimeTick > lastTimeTick) {
      return resetToNormalTick(currentTimeTick);
    }

    if (currentSeq > MAX_SEQ) {
      if (overCostCountInOneTerm >= topOverCostCount) {
        const refreshedTimeTick = getCurrentTimeTick();
        if (refreshedTimeTick > lastTimeTick) {
          return resetToNormalTick(refreshedTimeTick);
        }
        // Start a new drift term without blocking the browser main thread.
        overCostCountInOneTerm = 1;
      } else {
        overCostCountInOneTerm += 1;
      }
      lastTimeTick += 1n;
      currentSeq = MIN_SEQ;
    }

    const id = calcId(lastTimeTick, workerId, currentSeq);
    currentSeq += 1n;
    return id;
  }

  function nextNormalId(): string {
    const currentTimeTick = getCurrentTimeTick();
    if (currentTimeTick < lastTimeTick) {
      return nextTurnBackId();
    }

    if (inTurnBack) {
      inTurnBack = false;
      turnBackSlotsUsed = 0n;
    }

    if (currentTimeTick > lastTimeTick) {
      return resetToNormalTick(currentTimeTick);
    }

    if (currentSeq > MAX_SEQ) {
      return enterOverCostDrift();
    }

    const id = calcId(lastTimeTick, workerId, currentSeq);
    currentSeq += 1n;
    return id;
  }

  return {
    workerId,
    nextId(): string {
      return isOverCost ? nextOverCostId() : nextNormalId();
    },
  };
}

const defaultSnowflakeGenerator = createSnowflakeIdGenerator();

/**
 * Generates a unique 64-bit Snowflake Drift ID string that works in both HTTP and HTTPS contexts.
 */
export function createSnowflakeId(): string {
  return defaultSnowflakeGenerator.nextId();
}

/**
 * Generates an RFC 4122 v4 UUID using crypto.randomUUID when available, falling back to getRandomValues on HTTP LAN origins.
 */
export function createFallbackUuid(): string {
  if (typeof globalThis.crypto?.randomUUID === "function") {
    return globalThis.crypto.randomUUID();
  }
  const bytes = randomBytes(16);
  bytes[6] = (bytes[6]! & 0x0f) | 0x40;
  bytes[8] = (bytes[8]! & 0x3f) | 0x80;
  const hex = Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20, 32)}`;
}

/**
 * Installs a crypto.randomUUID fallback on non-secure HTTP origins so frozen SDK packages do not crash.
 */
export function ensureCryptoRandomUuid(): void {
  const cryptoObj = globalThis.crypto;
  if (!cryptoObj || typeof cryptoObj.randomUUID === "function") return;
  if (typeof cryptoObj.getRandomValues !== "function") return;
  try {
    Object.defineProperty(cryptoObj, "randomUUID", {
      value: () => createFallbackUuid(),
      configurable: true,
      writable: true,
    });
  } catch {
    // Ignore locked Crypto instances in restricted browser environments.
  }
}
