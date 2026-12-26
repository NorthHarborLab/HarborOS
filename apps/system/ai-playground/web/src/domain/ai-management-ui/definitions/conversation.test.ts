import { expect, it } from "vitest";
import { messageCount, requestMessages } from "./conversation";
import { runningResult } from "./streamResult";
import { defaultConfiguration, testDefinition, type AiTestTurn } from "./testTypes";

function turn(
  id: string,
  prompt: string,
  output: string,
  status: AiTestTurn["result"]["status"] = "succeeded",
  reasoning = "不会回传的思考",
): AiTestTurn {
  return {
    id,
    kind: "text",
    prompt,
    requestParts: [{ text: prompt, type: "text" }],
    result: { ...runningResult(true), output, reasoning, status },
  };
}

it("builds two-turn context with one leading system message and excludes reasoning", () => {
  const configuration = {
    ...defaultConfiguration(),
    system: "只回答事实",
  };
  const messages = requestMessages(
    configuration,
    testDefinition("text"),
    [turn("one", "第一问", "第一答"), turn("two", "第二问", "第二答")],
    "第三问",
  );

  expect(messages).toEqual([
    { role: "System", parts: [{ type: "text", text: "只回答事实" }] },
    { role: "User", parts: [{ type: "text", text: "第一问" }] },
    { role: "Assistant", parts: [{ type: "text", text: "第一答" }] },
    { role: "User", parts: [{ type: "text", text: "第二问" }] },
    { role: "Assistant", parts: [{ type: "text", text: "第二答" }] },
    { role: "User", parts: [{ type: "text", text: "第三问" }] },
  ]);
});

it("sends only system and current user when context is disabled", () => {
  const messages = requestMessages(
    { ...defaultConfiguration(), contextEnabled: false, system: "系统提示" },
    testDefinition("text"),
    [turn("one", "旧问题", "旧回答")],
    "当前问题",
  );

  expect(messages).toEqual([
    { role: "System", parts: [{ type: "text", text: "系统提示" }] },
    { role: "User", parts: [{ type: "text", text: "当前问题" }] },
  ]);
});

it("keeps failed, cancelled and empty turns out of later context", () => {
  const turns = [
    turn("ok", "有效问题", "有效回答"),
    turn("failed", "失败问题", "部分输出", "failed"),
    turn("cancelled", "取消问题", "部分输出", "cancelled"),
    turn("empty", "空问题", "", "empty"),
  ];
  const configuration = defaultConfiguration();

  expect(requestMessages(configuration, testDefinition("text"), turns, "下一问")).toEqual([
    { role: "User", parts: [{ type: "text", text: "有效问题" }] },
    { role: "Assistant", parts: [{ type: "text", text: "有效回答" }] },
    { role: "User", parts: [{ type: "text", text: "下一问" }] },
  ]);
  expect(messageCount(configuration, turns)).toBe(3);
});

it("preserves the image parts from a successful vision turn for later questions", () => {
  const configuration = {
    ...defaultConfiguration(),
    imageUrl: "https://example.com/current.png",
  };
  const previous = turn("old", "上一张图是什么", "一只猫");
  previous.requestParts.push({
    detail: "high",
    type: "image",
    url: "https://example.com/previous.png",
  });
  const messages = requestMessages(
    configuration,
    testDefinition("vision"),
    [previous],
    "这张图是什么",
  );

  expect(messages[0]?.parts).toEqual([
    { type: "text", text: "上一张图是什么" },
    { detail: "high", type: "image", url: "https://example.com/previous.png" },
  ]);
  expect(messages.at(-1)?.parts).toEqual([
    { type: "text", text: "这张图是什么" },
    { detail: "auto", type: "image", url: "https://example.com/current.png" },
  ]);
});

it("uses the prior vision image for a follow-up without silently adding it as a new attachment", () => {
  const configuration = {
    ...defaultConfiguration("vision"),
    imageSource: "upload" as const,
    uploadedImage: undefined,
  };
  const previous = turn("old", "图中有什么", "一只猫");
  previous.kind = "vision";
  previous.requestParts.push({
    detail: "auto",
    type: "image",
    url: "data:image/png;base64,AAAA",
  });

  const messages = requestMessages(
    configuration,
    testDefinition("vision"),
    [previous],
    "它是什么颜色",
  );

  expect(messages[0]?.parts).toHaveLength(2);
  expect(messages.at(-1)?.parts).toEqual([{ type: "text", text: "它是什么颜色" }]);
});

it("counts only eligible context turns toward the 200-message request limit", () => {
  const configuration = { ...defaultConfiguration(), system: "系统提示" };
  const successful = Array.from({ length: 99 }, (_, index) =>
    turn(`ok-${index}`, `问题${index}`, `回答${index}`),
  );
  const ignored = [turn("failed", "失败", "部分回答", "failed")];

  expect(messageCount(configuration, [...successful, ...ignored])).toBe(200);
  expect(messageCount(configuration, [...successful, turn("last", "最后一问", "最后一答")])).toBe(
    202,
  );
});
