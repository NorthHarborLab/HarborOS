import { expect, it } from "vitest";
import { copyPreview, exportSteps, importSteps } from "./browserSteps";
import { preparePreview, validatePreview, type PreviewDraft } from "./browserPreview";

const draft: PreviewDraft = {
  port: "5173",
  path: "/demo?private-query=abc",
  postPaths: "/save",
  screenshot: true,
  steps: [
    { id: 1, kind: "fill", target: "#name", value: "private-input" },
    {
      id: 2,
      kind: "upload",
      target: "#file",
      value: "",
      file: new File(["secret"], "private.xlsx"),
    },
    { id: 3, kind: "click", target: "#run", value: "" },
    { id: 4, kind: "expect", target: "#result", value: "private-result" },
  ],
};
it("replays the reviewed draft in memory and strips private payloads from local templates", async () => {
  const copy = copyPreview(draft);
  copy.steps[0]!.value = "changed";
  const plan = await preparePreview(draft);
  const bytes = exportSteps(plan);
  const text = new TextDecoder().decode(bytes);
  expect(text).not.toMatch(/private|c2VjcmV0|fileName|ticket/);
  const imported = await importSteps(new File([bytes], "plan.json"));
  expect(imported.path).toBe("/demo");
  expect(imported.postPaths).toBe("/save");
  expect(validatePreview(imported)).toContain("重新填写");
  imported.steps[0]!.value = "private-input";
  expect(validatePreview(imported)).toContain("选择文件");
  imported.steps[1]!.file = draft.steps[1]!.file;
  imported.steps[3]!.value = "private-result";
  expect(await preparePreview(imported)).toEqual({ ...plan, path: "/demo" });
});
it("rejects tampered templates without granting execution or accepting hidden data", async () => {
  const valid = JSON.parse(new TextDecoder().decode(exportSteps(await preparePreview(draft))));
  for (const extra of [
    { schema: "old" },
    { path: "//other" },
    { port: 8082 },
    { path: "/demo?hidden" },
    { ticket: "no" },
    { postPaths: ["/save", "/save"] },
    { postPaths: ["/save\n/submit"] },
    { steps: [{ kind: "__proto__", target: "x" }] },
    { steps: [{ kind: "upload", target: "#x", value: "hidden" }] },
    { steps: [{ kind: "click", target: "a > button" }] },
    { steps: [{ kind: "script", target: "x" }] },
  ])
    await expect(
      importSteps(new File([JSON.stringify({ ...valid, ...extra })], "plan.json")),
    ).rejects.toThrow();
  await expect(importSteps(new File([" ".repeat(65537)], "big.json"))).rejects.toThrow();
});
