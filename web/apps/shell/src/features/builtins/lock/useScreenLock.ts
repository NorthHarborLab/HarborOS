import type { StorageService } from "@desktop/contracts";
import { pbkdf2Sha256 } from "../../common/hash";
import { ref, watch, type Ref } from "vue";

interface LockIdentity {
  accountId: string;
  environmentId: string;
}

interface ScreenLockOptions {
  identity: () => LockIdentity | undefined;
  storage?: () => StorageService | undefined;
}

interface LockVerifierRecord {
  version: 1;
  algorithm: "PBKDF2-SHA-256";
  iterations: number;
  salt: string;
  verifier: string;
  updatedAt: string;
}

export type LockSetupMode = "set-and-lock" | "set" | "change";

export interface ScreenLock {
  locked: Ref<boolean>;
  hasPassword: Ref<boolean>;
  setupOpen: Ref<boolean>;
  setupMode: Ref<LockSetupMode>;
  busy: Ref<boolean>;
  error: Ref<string>;
  requestLock(): Promise<void>;
  openConfigure(): Promise<void>;
  reloadVerifier(): Promise<void>;
  configureAndLock(password: string): Promise<void>;
  savePassword(password: string, currentPassword?: string): Promise<boolean>;
  unlock(password: string): Promise<boolean>;
  reset(): void;
}

const SESSION_PREFIX = "mistyberry:screen-lock:active:v2:";
const VERIFIER_KEY = "lock-verifier:v1";
const ITERATIONS = 210_000;
const SALT_BYTES = 16;
const VERIFIER_BYTES = 32;
const encoder = new TextEncoder();

function sessionKey(identity: LockIdentity): string {
  return `${SESSION_PREFIX}${encodeURIComponent(identity.environmentId)}:${encodeURIComponent(identity.accountId)}`;
}

function currentSessionKey(options: ScreenLockOptions): string | undefined {
  const identity = options.identity();
  return identity?.accountId && identity.environmentId ? sessionKey(identity) : undefined;
}

function encodeBase64(value: Uint8Array): string {
  let binary = "";
  for (const byte of value) binary += String.fromCharCode(byte);
  return btoa(binary);
}

function decodeBase64(value: string): Uint8Array {
  const binary = atob(value);
  return Uint8Array.from(binary, (character) => character.charCodeAt(0));
}

function validVerifier(value: unknown): value is LockVerifierRecord {
  if (!value || typeof value !== "object") return false;
  const record = value as Partial<LockVerifierRecord>;
  if (
    record.version !== 1 ||
    record.algorithm !== "PBKDF2-SHA-256" ||
    typeof record.iterations !== "number" ||
    record.iterations < 100_000 ||
    !Number.isSafeInteger(record.iterations) ||
    typeof record.salt !== "string" ||
    typeof record.verifier !== "string"
  ) {
    return false;
  }
  try {
    return (
      decodeBase64(record.salt).byteLength >= SALT_BYTES &&
      decodeBase64(record.verifier).byteLength === VERIFIER_BYTES
    );
  } catch {
    return false;
  }
}

function readLockedFlag(key: string): boolean {
  try {
    return sessionStorage.getItem(key) === "1";
  } catch {
    return false;
  }
}

function writeLockedFlag(key: string, value: boolean): void {
  try {
    if (value) sessionStorage.setItem(key, "1");
    else sessionStorage.removeItem(key);
  } catch {
    // Best effort for current tab state.
  }
}

async function deriveVerifier(password: string, salt: Uint8Array, iterations: number) {
  return pbkdf2Sha256(encoder.encode(password), salt, iterations, VERIFIER_BYTES);
}

function equalBytes(left: Uint8Array, right: Uint8Array): boolean {
  if (left.byteLength !== right.byteLength) return false;
  let difference = 0;
  for (let index = 0; index < left.byteLength; index += 1) {
    difference |= (left[index] ?? 0) ^ (right[index] ?? 0);
  }
  return difference === 0;
}

export function useScreenLock(options: ScreenLockOptions): ScreenLock {
  const locked = ref(false);
  const hasPassword = ref(false);
  const setupOpen = ref(false);
  const setupMode = ref<LockSetupMode>("set-and-lock");
  const busy = ref(false);
  const error = ref("");
  let lastSessionKey: string | undefined;
  let operationEpoch = 0;

  async function readVerifier(): Promise<LockVerifierRecord | undefined> {
    const store = options.storage?.();
    if (!store) return undefined;
    const entry = await store.get<unknown>(VERIFIER_KEY);
    if (!entry) return undefined;
    if (!validVerifier(entry.value)) throw new Error("invalid lock verifier");
    return entry.value;
  }

  async function createVerifier(password: string): Promise<LockVerifierRecord> {
    const salt = crypto.getRandomValues(new Uint8Array(SALT_BYTES));
    const verifier = await deriveVerifier(password, salt, ITERATIONS);
    return {
      version: 1,
      algorithm: "PBKDF2-SHA-256",
      iterations: ITERATIONS,
      salt: encodeBase64(salt),
      verifier: encodeBase64(verifier),
      updatedAt: new Date().toISOString(),
    };
  }

  async function reloadVerifier(): Promise<void> {
    const key = currentSessionKey(options);
    const expectedEpoch = operationEpoch;
    if (!key) {
      hasPassword.value = false;
      return;
    }
    try {
      const record = await readVerifier();
      if (currentSessionKey(options) !== key || operationEpoch !== expectedEpoch) return;
      hasPassword.value = Boolean(record);
    } catch {
      if (currentSessionKey(options) !== key || operationEpoch !== expectedEpoch) return;
      hasPassword.value = false;
      if (locked.value) {
        error.value = "锁屏校验信息已损坏，请退出后重新登录。";
      }
    }
  }

  function initialize(key: string | undefined): void {
    operationEpoch += 1;
    if (key) lastSessionKey = key;
    setupOpen.value = false;
    setupMode.value = "set-and-lock";
    busy.value = false;
    error.value = "";
    hasPassword.value = false;
    if (!key) {
      locked.value = false;
      return;
    }
    locked.value = readLockedFlag(key);
    void reloadVerifier();
  }

  watch(() => currentSessionKey(options), initialize, { immediate: true });
  watch(
    () => options.storage?.(),
    () => {
      void reloadVerifier();
    },
  );

  async function requestLock(): Promise<void> {
    const key = currentSessionKey(options);
    if (!key || busy.value) return;
    error.value = "";
    try {
      const record = await readVerifier();
      if (currentSessionKey(options) !== key) return;
      hasPassword.value = Boolean(record);
      if (!record) {
        setupMode.value = "set-and-lock";
        setupOpen.value = true;
        return;
      }
      writeLockedFlag(key, true);
      setupOpen.value = false;
      locked.value = true;
    } catch {
      setupOpen.value = false;
      locked.value = true;
      error.value = "锁屏校验信息已损坏，请退出后重新登录。";
    }
  }

  async function openConfigure(): Promise<void> {
    const key = currentSessionKey(options);
    if (!key || busy.value) return;
    error.value = "";
    await reloadVerifier();
    setupMode.value = hasPassword.value ? "change" : "set";
    setupOpen.value = true;
  }

  async function savePassword(password: string, currentPassword?: string): Promise<boolean> {
    const key = currentSessionKey(options);
    const store = options.storage?.();
    if (!key || !store || busy.value || password.length < 6 || password.length > 64) return false;
    const expectedEpoch = operationEpoch;
    busy.value = true;
    error.value = "";
    try {
      const existing = await readVerifier();
      if (currentSessionKey(options) !== key || operationEpoch !== expectedEpoch) return false;
      if (existing && setupMode.value === "change") {
        if (!currentPassword) {
          error.value = "请输入当前锁屏密码。";
          return false;
        }
        const actual = await deriveVerifier(
          currentPassword,
          decodeBase64(existing.salt),
          existing.iterations,
        );
        if (currentSessionKey(options) !== key || operationEpoch !== expectedEpoch) return false;
        if (!equalBytes(actual, decodeBase64(existing.verifier))) {
          error.value = "当前锁屏密码不正确。";
          return false;
        }
      }

      const nextRecord = await createVerifier(password);
      if (currentSessionKey(options) !== key || operationEpoch !== expectedEpoch) return false;
      await store.set(VERIFIER_KEY, nextRecord, { ttlMs: null });
      hasPassword.value = true;
      const shouldLock = setupMode.value === "set-and-lock";
      setupOpen.value = false;
      if (shouldLock) {
        writeLockedFlag(key, true);
        locked.value = true;
      }
      return true;
    } catch {
      if (currentSessionKey(options) === key && operationEpoch === expectedEpoch) {
        error.value = "无法保存锁屏密码设置，请重试。";
      }
      return false;
    } finally {
      if (currentSessionKey(options) === key && operationEpoch === expectedEpoch)
        busy.value = false;
    }
  }

  async function configureAndLock(password: string): Promise<void> {
    setupMode.value = "set-and-lock";
    await savePassword(password);
  }

  async function unlock(password: string): Promise<boolean> {
    const key = currentSessionKey(options);
    if (!key || busy.value) return false;
    const expectedEpoch = operationEpoch;
    busy.value = true;
    error.value = "";
    try {
      const record = await readVerifier();
      if (!record) throw new Error("invalid lock verifier");
      const actual = await deriveVerifier(password, decodeBase64(record.salt), record.iterations);
      if (currentSessionKey(options) !== key || operationEpoch !== expectedEpoch) return false;
      if (!equalBytes(actual, decodeBase64(record.verifier))) {
        error.value = "密码不正确，请重试。";
        return false;
      }
      writeLockedFlag(key, false);
      locked.value = false;
      return true;
    } catch {
      if (currentSessionKey(options) === key && operationEpoch === expectedEpoch) {
        locked.value = true;
        error.value = "锁屏校验信息已损坏，请退出后重新登录。";
      }
      return false;
    } finally {
      if (currentSessionKey(options) === key && operationEpoch === expectedEpoch)
        busy.value = false;
    }
  }

  function reset(): void {
    const key = currentSessionKey(options) ?? lastSessionKey;
    operationEpoch += 1;
    try {
      if (key) sessionStorage.removeItem(key);
    } catch {
      // Best effort cleanup on sign-out.
    } finally {
      lastSessionKey = undefined;
      locked.value = false;
      hasPassword.value = false;
      setupOpen.value = false;
      setupMode.value = "set-and-lock";
      busy.value = false;
      error.value = "";
    }
  }

  return {
    locked,
    hasPassword,
    setupOpen,
    setupMode,
    busy,
    error,
    requestLock,
    openConfigure,
    reloadVerifier,
    configureAndLock,
    savePassword,
    unlock,
    reset,
  };
}
