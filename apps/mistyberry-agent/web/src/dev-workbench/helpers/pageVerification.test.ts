import { describe, expect, it } from "vitest";
import {
  readPlan,
  templateFile,
  validatePlan,
  reportText,
  screenshotFile,
  type Report,
} from "./pageVerification";

const proposal = {
  port: 5173,
  path: "/demo?token=private",
  steps: [
    { kind: "visible", target: "h1" },
    { kind: "fill", target: "[data-testid=title]", value: "private" },
    { kind: "click", target: "#save" },
    { kind: "expect", target: ".status", value: "saved" },
  ],
};
const block = (data: unknown) =>
  "Proposed\n" + "\x60\x60\x60mistyberry-browser\r\n" + JSON.stringify(data) + "\r\n\x60\x60\x60";
const read = (data: unknown) => readPlan(block(data), "message");

describe("page verification", () => {
  it("accepts exactly one fenced suggestion without approving any action", () => {
    expect(read(proposal)).toEqual({ ...proposal, screenshot: false });
    expect(() => readPlan(JSON.stringify(proposal), "message")).toThrow();
    expect(() => readPlan(block(proposal) + "\n" + block(proposal), "message")).toThrow();
  });
  it.each([
    { workspaceId: "other" },
    { screenshot: true },
    { runId: "id" },
    { port: "5173" },
    { port: 80 },
    { port: 65536 },
    { port: 3000.1 },
    { steps: Array(13).fill(proposal.steps[0]) },
  ])("rejects untrusted options %j", (overrides) => {
    expect(() => read({ ...proposal, ...overrides })).toThrow();
  });
  it.each([
    "//host",
    "https://host",
    "%2Ffoo",
    "/%2E./file",
    "/a/./b",
    "/a/%252f",
    "/%5cadmin",
    "/%0a",
    "/a#part",
    "/_MistyBerry/preview",
    "/x\n",
  ])("rejects path %s", (path) => {
    expect(() => read({ ...proposal, path })).toThrow();
  });
  it.each([
    { kind: "script" },
    { target: "body *" },
    { target: "input:checked" },
    { target: "a,b" },
    { kind: "fill" },
    { kind: "fill", value: "a\nb" },
    { kind: "expect", value: "x".repeat(513) },
    { value: "unexpected" },
    { user: "guest" },
  ])("rejects unsafe steps %j", (patch) => {
    expect(() =>
      read({ ...proposal, steps: [{ kind: "click", target: "#name", ...patch }] }),
    ).toThrow();
  });
  it("does not export query, values or screenshot consent and requires re-entry", () => {
    const json = new TextDecoder().decode(templateFile({ ...read(proposal), screenshot: true }));
    expect(json).not.toMatch(/private|saved|token|screenshot/);
    const plan = readPlan(json, "template");
    expect(plan.screenshot).toBe(false);
    expect(validatePlan(plan)).not.toBe("");
    plan.steps[1]!.value = "test";
    plan.steps[3]!.value = "test";
    expect(validatePlan(plan)).toBe("");
    expect(() =>
      readPlan(JSON.stringify({ ...proposal, schema: "mistyberry.page-check.v1" }), "template"),
    ).toThrow();
  });
  it("exports only fixed summary fields", () => {
    const report = {
      ...proposal,
      runId: "private",
      code: "ok",
      before: "private",
      after: "private",
      results: [{ kind: "click", code: "ok", elapsedMs: 5 }],
      network: { errors: 0, blocked: 1 },
      console: { errors: 1 },
    } as unknown as Report;
    expect(reportText(report)).toContain("5173");
    expect(reportText(report)).not.toMatch(/private|saved|token|#save/);
  });
  it("allows bounded JPEG files only", () => {
    expect(screenshotFile("/9j/2Q==").type).toBe("image/jpeg");
    for (const bad of [
      "",
      "/9j/AA==",
      "data:image/jpeg;base64,/9j/2Q==",
      "/9j/" + "a".repeat(699052),
    ])
      expect(() => screenshotFile(bad)).toThrow();
  });
});
