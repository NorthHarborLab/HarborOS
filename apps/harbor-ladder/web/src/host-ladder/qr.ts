export async function parseQr(file: File) {
  if (file.size > 8388608) throw new Error("图片过大");
  const image = await createImageBitmap(file);
  try {
    const canvas = document.createElement("canvas");
    const scale = Math.min(1, 1600 / Math.max(image.width, image.height));
    canvas.width = image.width * scale;
    canvas.height = image.height * scale;
    const context = canvas.getContext("2d");
    if (!context) throw new Error("无法读取图片");
    context.drawImage(image, 0, 0, canvas.width, canvas.height);
    const jsQR = (await import("jsqr")).default;
    const result = jsQR(
      context.getImageData(0, 0, canvas.width, canvas.height).data,
      canvas.width,
      canvas.height,
    );
    if (!result) throw new Error("无二维码");
    return result.data;
  } finally {
    image.close();
  }
}
