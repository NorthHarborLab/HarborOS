import { t } from "../i18n";
import { imageFileIssue } from "./testRequest";
import type { UploadedImage } from "./testTypes";

export async function readUploadedImage(file: File): Promise<UploadedImage> {
  const metadataIssue = imageFileIssue(file);
  if (metadataIssue) throw new Error(metadataIssue);
  if (!(await imageSignatureMatches(file))) throw new Error(t("upload.signatureMismatch"));
  const dataUrl = await readDataUrl(file);
  const dimensions = await imageDimensions(dataUrl);
  return {
    dataUrl,
    height: dimensions.height,
    name: file.name,
    size: file.size,
    type: file.type,
    width: dimensions.width,
  };
}

async function imageSignatureMatches(file: File): Promise<boolean> {
  const bytes = new Uint8Array(await file.slice(0, 12).arrayBuffer());
  if (file.type === "image/png")
    return [137, 80, 78, 71, 13, 10, 26, 10].every((value, index) => bytes[index] === value);
  if (file.type === "image/jpeg") return bytes[0] === 255 && bytes[1] === 216 && bytes[2] === 255;
  return (
    file.type === "image/webp" &&
    String.fromCharCode(...bytes.slice(0, 4)) === "RIFF" &&
    String.fromCharCode(...bytes.slice(8, 12)) === "WEBP"
  );
}

function readDataUrl(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onerror = () => reject(new Error(t("upload.readFailed")));
    reader.onload = () =>
      typeof reader.result === "string"
        ? resolve(reader.result)
        : reject(new Error(t("upload.readFailed")));
    reader.readAsDataURL(file);
  });
}

function imageDimensions(dataUrl: string): Promise<{ height: number; width: number }> {
  return new Promise((resolve, reject) => {
    const image = new Image();
    image.onerror = () => reject(new Error(t("upload.decodeFailed")));
    image.onload = () => {
      if (image.naturalWidth < 1 || image.naturalHeight < 1) {
        reject(new Error(t("upload.invalidDimensions")));
        return;
      }
      resolve({ height: image.naturalHeight, width: image.naturalWidth });
    };
    image.src = dataUrl;
  });
}
