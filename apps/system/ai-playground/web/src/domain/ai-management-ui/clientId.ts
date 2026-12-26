const SNOWFLAKE_EPOCH_MS = BigInt(Date.UTC(2025, 0, 1));
const workerBytes = new Uint8Array(2);
if (typeof globalThis.crypto?.getRandomValues === "function") {
  globalThis.crypto.getRandomValues(workerBytes);
}
const workerId = BigInt((workerBytes[0]! << 8) | workerBytes[1]!) & 0x3ffn;
let lastMs = 0n;
let sequence = 0n;

export function createClientId(): string {
  let ms = BigInt(Date.now());
  if (ms < SNOWFLAKE_EPOCH_MS) ms = SNOWFLAKE_EPOCH_MS;
  if (ms < lastMs) ms = lastMs;
  if (ms === lastMs) {
    sequence = (sequence + 1n) & 0xfffn;
    if (sequence === 0n) ms += 1n;
  } else {
    sequence = 0n;
  }
  lastMs = ms;
  return (((ms - SNOWFLAKE_EPOCH_MS) << 22n) | (workerId << 12n) | sequence).toString(10);
}
