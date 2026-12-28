export function initialMediaPermissions() {
  return { preview: false, derive: false, largeVideo: false, allowPublish: false };
}

export type MediaPermissions = ReturnType<typeof initialMediaPermissions>;
export type MediaPermission = keyof MediaPermissions;

export const requires: Partial<Record<MediaPermission, MediaPermission>> = {
  derive: "preview",
  largeVideo: "preview",
  allowPublish: "derive",
};

export function togglePermission(
  current: MediaPermissions,
  key: MediaPermission,
): MediaPermissions {
  const parent = requires[key];
  if (parent && !current[parent]) return current;
  const next = { ...current, [key]: !current[key] };
  // 撤销上级授权后，即使再次开启，也不能自动恢复先前的可选授权。
  if (!next.preview) return initialMediaPermissions();
  if (!next.derive) next.allowPublish = false;
  return next;
}
