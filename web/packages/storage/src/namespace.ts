export interface StorageIdentity {
  accountId: string;
  environmentId: string;
  appId: string;
}
export function storageDatabaseName(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
): string {
  return `desktop-${encode(identity.environmentId)}-${encode(identity.accountId)}.sqlite3`;
}
export function storageNamespace(identity: StorageIdentity): string {
  return encode(identity.appId);
}
export function storageLockName(
  identity: Pick<StorageIdentity, "accountId" | "environmentId">,
): string {
  return `mistyberry:${storageDatabaseName(identity)}`;
}
function encode(value: string): string {
  if (!value || value.length > 256)
    throw new Error("Storage identity fields must contain 1 to 256 characters");
  return [...new TextEncoder().encode(value)]
    .map((byte) => byte.toString(16).padStart(2, "0"))
    .join("");
}
