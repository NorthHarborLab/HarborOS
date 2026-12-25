import type { DesktopProfile } from "@desktop/contracts";
import { request } from "../auth/api";

export async function getProfile(signal?: AbortSignal): Promise<DesktopProfile> {
  const value = await request<Partial<DesktopProfile>>("/api/identity/auth/profile", { signal });
  if (
    !value ||
    typeof value.id !== "string" ||
    typeof value.username !== "string" ||
    typeof value.displayName !== "string" ||
    typeof value.hasAvatar !== "boolean" ||
    (value.email !== null && typeof value.email !== "string")
  )
    throw new Error("个人资料响应格式错误");
  return {
    id: value.id,
    username: value.username,
    displayName: value.displayName,
    email: value.email,
    hasAvatar: value.hasAvatar,
  };
}

export async function updateProfile(displayName: string, signal?: AbortSignal): Promise<void> {
  await request("/api/identity/auth/profile", {
    method: "PUT",
    signal,
    body: JSON.stringify({ displayName }),
  });
}
