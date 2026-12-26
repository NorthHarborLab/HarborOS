import { reactive } from "vue";
import { expect, it } from "vitest";
import { plainDto } from "./plainDto";

it("removes nested reactive proxies while preserving wire strings", () => {
  const source = reactive({
    version: "9007199254740993",
    workflowJson: { nodes: { generate: { inputs: { duration: 5 } } } },
    inputs: [{ name: "prompt", nodeId: "generate", inputName: "prompt" }],
    pricing: [{ unitPrice: "0.100000000000000001", unitQuantity: "1000000" }],
  });

  const result = plainDto(source);

  expect(() => structuredClone(result)).not.toThrow();
  expect(result).toEqual({
    version: "9007199254740993",
    workflowJson: { nodes: { generate: { inputs: { duration: 5 } } } },
    inputs: [{ name: "prompt", nodeId: "generate", inputName: "prompt" }],
    pricing: [{ unitPrice: "0.100000000000000001", unitQuantity: "1000000" }],
  });
});
