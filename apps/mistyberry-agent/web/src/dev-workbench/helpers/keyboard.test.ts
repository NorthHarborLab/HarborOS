import { describe, expect, it, vi } from "vitest";
import { handleEnter, isCompositionKey } from "./keyboard";

describe("工作台输入法与快捷键", () => {
  it.each([
    { isComposing: true, keyCode: 13 },
    { isComposing: false, keyCode: 229 },
  ])("选词回车不触发应用操作，也不取消输入法默认处理 %o", (state) => {
    const action = vi.fn();
    const event = { ...state, key: "Enter", preventDefault: vi.fn() };
    expect(isCompositionKey(event)).toBe(true);
    handleEnter(event, action);
    expect(action).not.toHaveBeenCalled();
    expect(event.preventDefault).not.toHaveBeenCalled();
  });

  it("普通按键保留默认行为，组字结束后的回车仅调用一次", () => {
    const action = vi.fn();
    const preventDefault = vi.fn();
    const state = { isComposing: false, preventDefault };
    handleEnter({ ...state, key: "a", keyCode: 65 }, action);
    expect(action).not.toHaveBeenCalled();
    expect(preventDefault).not.toHaveBeenCalled();
    handleEnter({ ...state, key: "Enter", keyCode: 13 }, action);
    expect(preventDefault).toHaveBeenCalledOnce();
    expect(action).toHaveBeenCalledOnce();
  });
});
