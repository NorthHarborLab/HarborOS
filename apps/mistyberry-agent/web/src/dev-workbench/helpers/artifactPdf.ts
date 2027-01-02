import { reportLines, type ArtifactReport } from "./artifactReview";

const width = 1240;
const height = 1754;
const rows = 50;
const pages = 24;
type Row = { label: string; text: string; heading: boolean };

function layout(data: ArtifactReport, ctx: CanvasRenderingContext2D) {
  const result: Row[] = [];
  const segmenter = new Intl.Segmenter(undefined, { granularity: "grapheme" });
  function add(text: string, label = "", heading = false) {
    let part = "";
    let size = 0;
    const push = () => {
      if (result.length >= rows * pages)
        throw new Error("最多导出 24 页 PDF，请改用 Markdown 或 JSON");
      result.push({ label, text: part, heading });
      part = "";
      size = 0;
      label = "";
    };
    for (const { segment } of segmenter.segment(text.replaceAll("\t", "    "))) {
      const advance = ctx.measureText(segment).width;
      if (size + advance > 988 && part) push();
      part += segment;
      size += advance;
    }
    push();
  }
  for (const line of reportLines(data)) for (const part of line.split(/\r\n?|\n/u)) add(part);
  add("产物内容", "", true);
  data.content.split(/\r\n?|\n/u).forEach((line, index) => add(line, String(index + 1)));
  data.notes.forEach((note, index) => {
    add("反馈 " + (index + 1) + "   /   第 " + note.first + "-" + note.last + " 行", "", true);
    for (const line of note.comment.split(/\r\n?|\n/u)) add(line);
  });
  return result;
}

function reportColors() {
  const theme = getComputedStyle(document.documentElement);
  const token = (name: string, fallback: string) => theme.getPropertyValue(name).trim() || fallback;
  return {
    paper: token("--surface", "Canvas"),
    heading: token("--accent", "LinkText"),
    highlight: token("--surface-subtle", "ButtonFace"),
    muted: token("--text-muted", "GrayText"),
    text: token("--text-strong", "CanvasText"),
  };
}

function page(
  ctx: CanvasRenderingContext2D,
  lines: Row[],
  index: number,
  count: number,
  colors: ReturnType<typeof reportColors>,
) {
  ctx.fillStyle = colors.paper;
  ctx.fillRect(0, 0, width, height);
  ctx.fillStyle = colors.heading;
  ctx.font = "bold 27px sans-serif";
  ctx.fillText("MistyBerry    /    会话产物", 76, 86);
  ctx.font = "20px sans-serif";
  ctx.fillText(index + 1 + "  /  " + count, 1068, 86);
  ctx.fillRect(76, 110, 1088, 3);
  for (const [i, row] of lines.entries()) {
    const y = 155 + i * 30;
    if (row.heading) {
      ctx.fillStyle = colors.highlight;
      ctx.fillRect(76, y - 22, 1088, 30);
    }
    ctx.font = "18px monospace";
    ctx.fillStyle = colors.muted;
    ctx.fillText(row.label, 76, y, 70);
    ctx.fillStyle = row.heading ? colors.heading : colors.text;
    ctx.font = row.heading ? "bold 21px sans-serif" : "20px monospace";
    if (row.text) ctx.fillText(row.text, 158, y, 1000);
  }
  ctx.fillStyle = colors.muted;
  ctx.fillRect(76, 1660, 1088, 1);
  ctx.font = "18px sans-serif";
  ctx.fillText("行号对应会话快照，折行不重复编号", 76, 1696);
}

// PDF 仅包含客户端绘制的 JPEG 页面，不嵌入用户提供的标记、动作或链接。
function assemble(images: Uint8Array<ArrayBuffer>[]) {
  const chunks: BlobPart[] = [];
  const offsets: number[] = [];
  let size = 0;
  function write(value: string | Uint8Array<ArrayBuffer>) {
    const bytes = typeof value === "string" ? new TextEncoder().encode(value) : value;
    chunks.push(bytes);
    size += bytes.byteLength;
  }
  function object(body: string) {
    offsets.push(size);
    write(offsets.length + " 0 obj\n" + body + "\n");
  }
  write("%PDF-1.4\n%âãÏÓ\n");
  object("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
  object(
    "<< /Type /Pages /Count " +
      images.length +
      " /Kids [" +
      images.map((_, i) => 3 + i * 3 + " 0 R").join(" ") +
      "] >>\nendobj",
  );
  images.forEach((image, i) => {
    const resource = 4 + i * 3;
    object(
      "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Img " +
        resource +
        " 0 R >> >> /Contents " +
        (resource + 1) +
        " 0 R >>\nendobj",
    );
    object(
      "<< /Type /XObject /Subtype /Image /Width " +
        width +
        " /Height " +
        height +
        " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " +
        image.length +
        " >>\nstream",
    );
    write(image);
    write("\nendstream\nendobj\n");
    const command = "q 595 0 0 842 0 0 cm /Img Do Q\n";
    object("<< /Length " + command.length + " >>\nstream\n" + command + "endstream\nendobj");
  });
  const xref = size;
  write("xref\n0 " + (offsets.length + 1) + "\n0000000000 65535 f \n");
  for (const offset of offsets) write(String(offset).padStart(10, "0") + " 00000 n \n");
  write(
    "trailer\n<< /Size " +
      (offsets.length + 1) +
      " /Root 1 0 R >>\nstartxref\n" +
      xref +
      "\n%%EOF\n",
  );
  return new Blob(chunks, { type: "application/pdf" });
}

export async function reportPdf(data: ArtifactReport, signal: AbortSignal) {
  if (data.content.length > 100000)
    throw new Error("PDF 正文最多 100000 字符，请改用 Markdown 或 JSON");
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  try {
    const ctx = canvas.getContext("2d");
    if (!ctx) throw new Error("当前浏览器无法绘制 PDF");
    ctx.font = "20px monospace";
    const lines = layout(data, ctx);
    const colors = reportColors();
    const images: Uint8Array<ArrayBuffer>[] = [];
    const count = Math.ceil(lines.length / rows);
    for (let i = 0; i < count; i++) {
      signal.throwIfAborted();
      page(ctx, lines.slice(i * rows, i * rows + rows), i, count, colors);
      const blob = await new Promise<Blob | null>((resolve) =>
        canvas.toBlob(resolve, "image/jpeg", 0.94),
      );
      if (!blob || blob.type !== "image/jpeg") throw new Error("当前浏览器无法编码 PDF");
      images.push(new Uint8Array(await blob.arrayBuffer()));
    }
    signal.throwIfAborted();
    return assemble(images);
  } finally {
    canvas.width = canvas.height = 0;
  }
}
