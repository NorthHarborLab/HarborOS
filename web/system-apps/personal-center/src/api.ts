import { createDesktopClient } from "@harbor/desktop-sdk";
export function connectProfile() {
  return createDesktopClient();
}
export type ProfileClient = ReturnType<typeof connectProfile>;
