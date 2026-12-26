import { gunzipSync, strFromU8 } from "fflate";

// 仅用于构建时生成的只读资源。使用前在本地还原，无需访问 CDN。
export function unpack<T>(base64: string): T {
  const bytes = Uint8Array.from(atob(base64), (char) => char.charCodeAt(0));
  return JSON.parse(strFromU8(gunzipSync(bytes)));
}
