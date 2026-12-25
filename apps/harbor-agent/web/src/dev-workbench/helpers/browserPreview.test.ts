import { expect, it } from "vitest";
import { preparePreview, validatePreview, type PreviewDraft } from "./browserPreview";
const draft: PreviewDraft = {
  port: "5173",
  path: "/demo",
  postPaths: " /save\n\n/ok ",
  screenshot: true,
  steps: [
    { id: 2, kind: "visible", target: "[data-testid=submit]", value: "ignored" },
    { id: 3, kind: "fill", target: "#name", value: " private " },
    { id: 1, kind: "upload", target: ".file", file: new File(["test"], "input.xlsx"), value: "" },
    { id: 4, kind: "download", target: "a", value: "" },
  ],
};
it("builds the reviewed plan with only the selected fields in action order", async () => {
  expect(await preparePreview(draft)).toEqual({
    port: 5173,
    path: "/demo",
    postPaths: ["/save", "/ok"],
    screenshot: true,
    steps: [
      { kind: "visible", target: "[data-testid=submit]" },
      { kind: "fill", target: "#name", value: " private " },
      { kind: "upload", target: ".file", fileName: "input.xlsx", value: "dGVzdA==" },
      { kind: "download", target: "a" },
    ],
  });
});
it("refuses untrusted paths, duplicate requests, selectors and oversized files before sending", () => {
  for (const invalid of [
    { port: "8082" },
    { path: "//remote" },
    { path: "/__harbor_preview/a" },
    { postPaths: "/x\n/x" },
    { postPaths: "/x/../y" },
    { steps: [...draft.steps, ...draft.steps] },
    { steps: Array(25).fill(draft.steps[0]) },
    { steps: [{ ...draft.steps[0]!, target: "input[type=file]" }] },
    { steps: [{ ...draft.steps[2]!, file: new File([new Uint8Array(1048577)], "too-big.xlsx") }] },
  ])
    expect(validatePreview({ ...draft, ...invalid })).not.toBe("");
});
