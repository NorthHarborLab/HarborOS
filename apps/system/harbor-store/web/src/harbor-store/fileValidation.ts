export const MAX_PACKAGE_BYTES = 64 * 1024 * 1024;

export function validatePackageFile(file: File, locale = "zh-CN"): string {
  const en = locale === "en-US";
  if (!file.name.toLowerCase().endsWith(".hpkg")) {
    return en ? "Only signed .hpkg packages are supported" : "仅支持上传 .hpkg 签名软件包";
  }
  if (file.size <= 0) {
    return en ? "Package file is empty" : "软件包文件为空";
  }
  if (file.size > MAX_PACKAGE_BYTES) {
    return en ? "Package size must not exceed 64 MiB" : "软件包大小不能超过 64 MiB";
  }
  return "";
}
