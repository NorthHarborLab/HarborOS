export const MAX_PACKAGE_BYTES = 64 * 1024 * 1024;

export function validatePackageFile(file: File): string {
  if (!file.name.toLowerCase().endsWith(".mbpkg")) return "仅支持上传 .mbpkg 签名软件包";
  if (file.size <= 0) return "软件包文件为空";
  if (file.size > MAX_PACKAGE_BYTES) return "软件包大小不能超过 64 MiB";
  return "";
}
