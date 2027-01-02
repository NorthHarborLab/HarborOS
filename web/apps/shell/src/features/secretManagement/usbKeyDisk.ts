export interface UsbKeyDiskPayload {
  schemaVersion: 1;
  keyDiskId: string;
  label: string;
  keyFingerprintSha256: string;
  pinProtected: boolean;
  /** Plain Base64 32-byte key when pinProtected is false. */
  deviceKeyBase64?: string;
  /** Encrypted envelope when pinProtected is true. */
  saltBase64?: string;
  ivBase64?: string;
  ciphertextBase64?: string;
  iterations?: number;
  createdAt: string;
}

export interface UnlockedUsbKey {
  keyDiskId: string;
  label: string;
  keyFingerprintSha256: string;
  deviceKeyBase64: string;
  source: "extension" | "fs-access" | "file";
}

export interface UsbKeyDiskDetection {
  available: boolean;
  provider: "extension" | "fs-access" | "file";
  extensionInstalled: boolean;
  fileSystemAccessSupported: boolean;
  unlocked: boolean;
  keyDiskId?: string;
  label?: string;
}

export interface MistyBerryKeyDiskExtensionBridge {
  isAvailable(): boolean | Promise<boolean>;
  detect(): Promise<{ keyDiskId: string; label: string; pinProtected: boolean } | null>;
  initDisk(label: string, pin?: string): Promise<UnlockedUsbKey>;
  readKey(expectedKeyDiskId?: string, pin?: string): Promise<UnlockedUsbKey>;
}

declare global {
  interface Window {
    __MISTYBERRY_KEYDISK_BRIDGE__?: MistyBerryKeyDiskExtensionBridge;
    showDirectoryPicker?: (options?: {
      mode?: "read" | "readwrite";
    }) => Promise<FileSystemDirectoryHandle>;
  }
}

const KEYDISK_DIR = ".mistyberry-keydisk";
const KEYDISK_FILE = "keydisk.json";
const PBKDF2_ITERATIONS = 600_000;

let activeKeyBytes: Uint8Array | null = null;
let activeMeta: {
  keyDiskId: string;
  label: string;
  keyFingerprintSha256: string;
  source: "extension" | "fs-access" | "file";
} | null = null;

function toBase64(bytes: Uint8Array): string {
  let binary = "";
  for (const byte of bytes) binary += String.fromCharCode(byte);
  return btoa(binary);
}

function fromBase64(base64: string): Uint8Array {
  const binary = atob(base64.trim());
  const out = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i += 1) out[i] = binary.charCodeAt(i);
  return out;
}

function toHex(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer);
  let hex = "";
  for (const byte of bytes) hex += byte.toString(16).padStart(2, "0");
  return hex;
}

function clearActiveKey(): void {
  if (activeKeyBytes) {
    activeKeyBytes.fill(0);
    activeKeyBytes = null;
  }
  activeMeta = null;
}

function requireSubtle(): SubtleCrypto {
  const subtle = globalThis.crypto?.subtle;
  if (!subtle) throw new Error("当前连接不支持 Web Crypto，请使用 HTTPS");
  return subtle;
}

export async function computeUsbKeyFingerprint(deviceKeyBytes: Uint8Array): Promise<string> {
  const prefix = new TextEncoder().encode("mistyberry-usbkey-fp-v1:");
  const input = new Uint8Array(prefix.length + deviceKeyBytes.length);
  try {
    input.set(prefix, 0);
    input.set(deviceKeyBytes, prefix.length);
    return toHex(await requireSubtle().digest("SHA-256", input));
  } finally {
    input.fill(0);
  }
}

async function derivePinKey(pin: string, salt: Uint8Array, iterations: number): Promise<CryptoKey> {
  const rawPin = new TextEncoder().encode(pin);
  try {
    const baseKey = await requireSubtle().importKey("raw", rawPin, "PBKDF2", false, ["deriveKey"]);
    return await requireSubtle().deriveKey(
      { name: "PBKDF2", salt: salt as BufferSource, iterations, hash: "SHA-256" },
      baseKey,
      { name: "AES-GCM", length: 256 },
      false,
      ["encrypt", "decrypt"],
    );
  } finally {
    rawPin.fill(0);
  }
}

async function buildPayload(
  label: string,
  pin?: string,
): Promise<{
  payload: UsbKeyDiskPayload;
  rawKey: Uint8Array;
}> {
  const rawKey = crypto.getRandomValues(new Uint8Array(32));
  const idBytes = crypto.getRandomValues(new Uint8Array(12));
  const keyDiskId = `hkd_${toHex(idBytes.buffer)}`;
  const keyFingerprintSha256 = await computeUsbKeyFingerprint(rawKey);
  const createdAt = new Date().toISOString();

  if (pin && pin.length > 0) {
    const salt = crypto.getRandomValues(new Uint8Array(16));
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const aesKey = await derivePinKey(pin, salt, PBKDF2_ITERATIONS);
    const cipher = await requireSubtle().encrypt(
      { name: "AES-GCM", iv: iv as BufferSource },
      aesKey,
      rawKey as BufferSource,
    );
    return {
      rawKey,
      payload: {
        schemaVersion: 1,
        keyDiskId,
        label,
        keyFingerprintSha256,
        pinProtected: true,
        saltBase64: toBase64(salt),
        ivBase64: toBase64(iv),
        ciphertextBase64: toBase64(new Uint8Array(cipher)),
        iterations: PBKDF2_ITERATIONS,
        createdAt,
      },
    };
  }

  return {
    rawKey,
    payload: {
      schemaVersion: 1,
      keyDiskId,
      label,
      keyFingerprintSha256,
      pinProtected: false,
      deviceKeyBase64: toBase64(rawKey),
      createdAt,
    },
  };
}

async function unwrapPayload(payload: UsbKeyDiskPayload, pin?: string): Promise<Uint8Array> {
  if (payload.schemaVersion !== 1 || !payload.keyDiskId || !payload.keyFingerprintSha256) {
    throw new Error("随身 U 盘密钥文件格式无效");
  }
  let rawKey: Uint8Array;
  if (payload.pinProtected) {
    if (!pin) throw new Error("该随身 U 盘已启用 PIN 保护，请输入解锁 PIN");
    if (!payload.saltBase64 || !payload.ivBase64 || !payload.ciphertextBase64) {
      throw new Error("随身 U 盘加密字段缺失");
    }
    const salt = fromBase64(payload.saltBase64);
    const iv = fromBase64(payload.ivBase64);
    const ciphertext = fromBase64(payload.ciphertextBase64);
    const iterations = payload.iterations ?? PBKDF2_ITERATIONS;
    const aesKey = await derivePinKey(pin, salt, iterations);
    try {
      const plain = await requireSubtle().decrypt(
        { name: "AES-GCM", iv: iv as BufferSource },
        aesKey,
        ciphertext as BufferSource,
      );
      rawKey = new Uint8Array(plain);
    } catch {
      throw new Error("随身 U 盘 PIN 错误或密钥文件已损坏");
    }
  } else {
    if (!payload.deviceKeyBase64) throw new Error("随身 U 盘根密钥数据缺失");
    rawKey = fromBase64(payload.deviceKeyBase64);
  }

  if (rawKey.length !== 32) {
    rawKey.fill(0);
    throw new Error("随身 U 盘根密钥长度无效");
  }
  const actualFp = await computeUsbKeyFingerprint(rawKey);
  if (actualFp !== payload.keyFingerprintSha256.toLowerCase()) {
    rawKey.fill(0);
    throw new Error("随身 U 盘密钥指纹校验失败");
  }
  return rawKey;
}

function storeActiveKey(
  rawKey: Uint8Array,
  meta: {
    keyDiskId: string;
    label: string;
    keyFingerprintSha256: string;
    source: "extension" | "fs-access" | "file";
  },
): void {
  clearActiveKey();
  activeKeyBytes = rawKey;
  activeMeta = meta;
}

function pickKeyFileFallback(): Promise<UsbKeyDiskPayload> {
  return new Promise((resolve, reject) => {
    const input = document.createElement("input");
    input.type = "file";
    input.accept = ".mistyberrykey,.json,application/json";
    input.addEventListener(
      "change",
      async () => {
        const file = input.files?.[0];
        if (!file) {
          reject(new Error("未选择随身 U 盘密钥文件"));
          return;
        }
        try {
          const text = await file.text();
          resolve(JSON.parse(text) as UsbKeyDiskPayload);
        } catch {
          reject(new Error("无法解析随身 U 盘密钥文件"));
        }
      },
      { once: true },
    );
    input.addEventListener("cancel", () => reject(new Error("已取消选择随身 U 盘密钥文件")), {
      once: true,
    });
    input.click();
  });
}

function downloadKeyFileFallback(payload: UsbKeyDiskPayload): void {
  const blob = new Blob([JSON.stringify(payload, null, 2)], { type: "application/json" });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = `${payload.keyDiskId}.mistyberrykey`;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** Detect available portable USB key disk drivers in the trusted Shell origin. */
export async function detectUsbKeyDriver(): Promise<UsbKeyDiskDetection> {
  const bridge = window.__MISTYBERRY_KEYDISK_BRIDGE__;
  const extensionInstalled = Boolean(bridge && (await bridge.isAvailable()));
  const fileSystemAccessSupported = typeof window.showDirectoryPicker === "function";
  const provider = extensionInstalled
    ? "extension"
    : fileSystemAccessSupported
      ? "fs-access"
      : "file";
  return {
    available: extensionInstalled || Boolean(globalThis.crypto?.subtle),
    provider,
    extensionInstalled,
    fileSystemAccessSupported,
    unlocked: activeKeyBytes !== null && activeMeta !== null,
    ...(activeMeta ? { keyDiskId: activeMeta.keyDiskId, label: activeMeta.label } : {}),
  };
}

/** Initialize a portable USB key disk on the user's computer (never on server host). */
export async function initPortableUsbKeyDisk(
  label: string,
  pin?: string,
): Promise<{ keyDiskId: string; label: string; keyFingerprintSha256: string; source: string }> {
  const trimmedLabel = label.trim() || "我的随身加密U盘";
  const bridge = window.__MISTYBERRY_KEYDISK_BRIDGE__;
  if (bridge && (await bridge.isAvailable())) {
    const unlocked = await bridge.initDisk(trimmedLabel, pin);
    storeActiveKey(fromBase64(unlocked.deviceKeyBase64), {
      keyDiskId: unlocked.keyDiskId,
      label: unlocked.label,
      keyFingerprintSha256: unlocked.keyFingerprintSha256,
      source: "extension",
    });
    return {
      keyDiskId: unlocked.keyDiskId,
      label: unlocked.label,
      keyFingerprintSha256: unlocked.keyFingerprintSha256,
      source: "extension",
    };
  }

  const { payload, rawKey } = await buildPayload(trimmedLabel, pin);
  if (typeof window.showDirectoryPicker === "function") {
    const dir = await window.showDirectoryPicker({ mode: "readwrite" });
    const keyDir = await dir.getDirectoryHandle(KEYDISK_DIR, { create: true });
    const fileHandle = await keyDir.getFileHandle(KEYDISK_FILE, { create: true });
    const writable = await fileHandle.createWritable();
    await writable.write(JSON.stringify(payload, null, 2));
    await writable.close();
    storeActiveKey(rawKey, {
      keyDiskId: payload.keyDiskId,
      label: payload.label,
      keyFingerprintSha256: payload.keyFingerprintSha256,
      source: "fs-access",
    });
    return {
      keyDiskId: payload.keyDiskId,
      label: payload.label,
      keyFingerprintSha256: payload.keyFingerprintSha256,
      source: "fs-access",
    };
  }

  downloadKeyFileFallback(payload);
  storeActiveKey(rawKey, {
    keyDiskId: payload.keyDiskId,
    label: payload.label,
    keyFingerprintSha256: payload.keyFingerprintSha256,
    source: "file",
  });
  return {
    keyDiskId: payload.keyDiskId,
    label: payload.label,
    keyFingerprintSha256: payload.keyFingerprintSha256,
    source: "file",
  };
}

/** Read and unlock an existing portable USB key disk purely in trusted Shell memory. */
export async function unlockPortableUsbKeyDisk(
  expectedKeyDiskId?: string,
  pin?: string,
): Promise<{ keyDiskId: string; label: string; keyFingerprintSha256: string; source: string }> {
  const bridge = window.__MISTYBERRY_KEYDISK_BRIDGE__;
  if (bridge && (await bridge.isAvailable())) {
    const unlocked = await bridge.readKey(expectedKeyDiskId, pin);
    storeActiveKey(fromBase64(unlocked.deviceKeyBase64), {
      keyDiskId: unlocked.keyDiskId,
      label: unlocked.label,
      keyFingerprintSha256: unlocked.keyFingerprintSha256,
      source: "extension",
    });
    return {
      keyDiskId: unlocked.keyDiskId,
      label: unlocked.label,
      keyFingerprintSha256: unlocked.keyFingerprintSha256,
      source: "extension",
    };
  }

  let payload: UsbKeyDiskPayload;
  let source: "fs-access" | "file";
  if (typeof window.showDirectoryPicker === "function") {
    const dir = await window.showDirectoryPicker({ mode: "read" });
    const keyDir = await dir.getDirectoryHandle(KEYDISK_DIR, { create: false });
    const fileHandle = await keyDir.getFileHandle(KEYDISK_FILE, { create: false });
    const file = await fileHandle.getFile();
    payload = JSON.parse(await file.text()) as UsbKeyDiskPayload;
    source = "fs-access";
  } else {
    payload = await pickKeyFileFallback();
    source = "file";
  }

  if (expectedKeyDiskId && payload.keyDiskId !== expectedKeyDiskId) {
    throw new Error("当前随身 U 盘与账号绑定的加密设备标识不一致");
  }
  const rawKey = await unwrapPayload(payload, pin);
  storeActiveKey(rawKey, {
    keyDiskId: payload.keyDiskId,
    label: payload.label,
    keyFingerprintSha256: payload.keyFingerprintSha256,
    source,
  });
  return {
    keyDiskId: payload.keyDiskId,
    label: payload.label,
    keyFingerprintSha256: payload.keyFingerprintSha256,
    source,
  };
}

/** Internal Shell-only helper to attach key material to HTTPS API requests (never sent to iframes). */
export function getUnlockedUsbKeyMaterial():
  | { keyDiskId: string; deviceKeyBase64: string; keyFingerprintSha256: string; label: string }
  | undefined {
  if (!activeKeyBytes || !activeMeta) return undefined;
  return {
    keyDiskId: activeMeta.keyDiskId,
    label: activeMeta.label,
    keyFingerprintSha256: activeMeta.keyFingerprintSha256,
    deviceKeyBase64: toBase64(activeKeyBytes),
  };
}

/** Zero and release any in-memory portable USB key material immediately. */
export function lockPortableUsbKeyDisk(): void {
  clearActiveKey();
}

if (typeof window !== "undefined") {
  window.addEventListener("beforeunload", clearActiveKey);
}
