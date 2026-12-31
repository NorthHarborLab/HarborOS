let state = "none";
export function workshopPreview(
  method: string,
  _path: string,
  body: Record<string, unknown>,
): unknown {
  if (method === "GET") return { state };
  if (body.action === "review") {
    const models = body.models as string[];
    return {
      mode: models.length ? "single" : "manual",
      rows: models.map((model) => ({
        model,
        stance: "uncertain",
        note: "Preview · 预览",
        references: [],
      })),
    };
  }
  if (body.action === "candidate")
    return {
      preview: true,
      sha256: "preview",
      files: { "manifest.json": JSON.stringify({ capabilities: [] }) },
    };
  if (body.action === "export") return { preview: true };
  state = body.action === "drill" ? "waiting" : "none";
  return { state };
}
