export interface ShareOptions {
  role: "viewer" | "commenter";
  download: boolean;
  expires: number;
}
export interface Policy extends Partial<ShareOptions> {
  id: string;
  collection: string;
  name: string;
  recipient: string;
}
export const shareDefaults = (): ShareOptions => ({
  role: "viewer",
  download: false,
  expires: 0,
});
export function sharePermission(item: Partial<ShareOptions>): ShareOptions {
  return {
    role: item.role ?? "viewer",
    download: item.download ?? false,
    expires: item.expires ?? 0,
  };
}
export const daysUntil = (days: number) => (days ? Date.now() + days * 86400000 : 0);
