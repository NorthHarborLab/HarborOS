export const cropViewport = 288;

export interface AvatarCrop {
  rotation: number;
  zoom: number;
  x: number;
  y: number;
}

export function cropGeometry(width: number, height: number, crop: AvatarCrop) {
  if (width <= 0 || height <= 0) throw new Error("图片尺寸无效");
  const rotated = Math.abs(crop.rotation % 180) === 90;
  const horizontal = rotated ? height : width;
  const vertical = rotated ? width : height;
  const zoom = Math.min(4, Math.max(1, crop.zoom));
  const scale = Math.max(cropViewport / horizontal, cropViewport / vertical) * zoom;
  const maxX = Math.max(0, (horizontal * scale - cropViewport) / 2);
  const maxY = Math.max(0, (vertical * scale - cropViewport) / 2);
  return {
    scale,
    x: Math.min(maxX, Math.max(-maxX, crop.x)) || 0,
    y: Math.min(maxY, Math.max(-maxY, crop.y)) || 0,
  };
}
