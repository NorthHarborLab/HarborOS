import { createHash } from "node:crypto";
import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";

export function sdkIntegrity(bytes) {
  return "sha512-" + createHash("sha512").update(bytes).digest("base64");
}

export function checkDesktopSdk(lock, id, directory, dependency) {
  const version = lock.applications[id];
  if (!Object.hasOwn(lock.applications, id) || !Object.hasOwn(lock.archives, version))
    return "桌面 SDK 版本未登记";
  const archive = "vendor/" + (Number(version.split(".")[0]) >= 2 ? "mistyberry-desktop-sdk-" : "harbor-desktop-sdk-") + version + ".tgz";
  if (dependency !== "file:" + archive) return "桌面 SDK 版本应为 " + version;
  const file = resolve(directory, archive);
  if (!existsSync(file)) return "桌面 SDK 归档缺失";
  if (sdkIntegrity(readFileSync(file)) !== lock.archives[version])
    return "桌面 SDK 归档内容与发布记录不一致";
}
