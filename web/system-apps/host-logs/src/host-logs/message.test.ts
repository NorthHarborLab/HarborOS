import { describe, expect, it } from "vitest";
import { describeMessage, highlight } from "./message";

describe("日志正文与字段", () => {
  it("按原顺序显示文本并标记级别、请求、地址、状态和耗时", () => {
    const text = "WARN GET /api 10.1.0.2:8080 404 15.5ms\n连接失败";
    const parts = highlight(text);
    expect(parts.map((t) => t.value).join("")).toBe(text);
    expect(parts.filter((t) => t.tone !== "plain")).toEqual([
      { value: "WARN", tone: "warning" },
      { value: "GET", tone: "info" },
      { value: "10.1.0.2:8080", tone: "info" },
      { value: "404", tone: "warning" },
      { value: "15.5ms", tone: "info" },
      { value: "失败", tone: "danger" },
    ]);
  });
  it("识别带引号的值，保留多行原始消息", () => {
    const text = '开始请求 method=GET status=504 msg="slow response"\ntrace';
    const { body, fields } = describeMessage(text);
    expect(body).toBe(text);
    expect(fields).toEqual([
      { label: "method", value: "GET" },
      { label: "status", value: "504" },
      { label: "msg", value: "slow response" },
    ]);
    expect(highlight(text)).toContainEqual({ value: "504", tone: "danger" });
    expect(highlight("status=200")).toContainEqual({ value: "200", tone: "success" });
  });
  it("服务自带的消息对象拆为正文和字段，不展现序列化语法或舍入标识符", () => {
    const text = '{"Message":"请求超时","traceId":9007199254740993,"ctx":{"retry":false}}';
    const { body, preview, fields } = describeMessage(text);
    expect(body).toBe("请求超时");
    expect(preview).toBe(body);
    expect(fields).toEqual([
      { label: "traceId", value: "9007199254740993" },
      { label: "ctx.retry", value: "false" },
    ]);
  });
  it("进程标识和端口不使用状态码颜色", () => {
    expect(highlight("500", "pid")).toEqual([{ value: "500", tone: "plain" }]);
    expect(
      highlight("pid=503 port=443").some(
        (part) => part.tone === "danger" || part.tone === "warning",
      ),
    ).toBe(false);
  });
  it("去除终端控制色，不改写其他内容", () => {
    expect(describeMessage("\u001b[31mERROR\u001b[0m").body).toBe("ERROR");
  });
  it.each(['{"broken":', "<script>alert(1)</script>", "a".repeat(65538)])(
    "任意原文保持可读",
    (message) => {
      expect(
        highlight(describeMessage(message).body)
          .map((t) => t.value)
          .join(""),
      ).toBe(message);
    },
  );
});
