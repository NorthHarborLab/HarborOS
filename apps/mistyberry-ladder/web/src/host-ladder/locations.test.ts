import { setDesktopLocale } from "@mistyberry/desktop-sdk/ui/locale";
import { effectScope, nextTick, shallowRef } from "vue";
import { afterEach, expect, it, vi } from "vitest";
import { describeLocation, useNodeLocations, type NodeLocations } from "./locations";

const item = { id: "a", country: "jP", ip: "2001:db8::1" };
const reply = { tag: "20261229", items: [item] };
afterEach(() => setDesktopLocale("zh-CN"));

it("按 ISO 码显示国旗和本地化地区名，保留服务器 IPv6 和数据版本", () => {
  expect(describeLocation(item, reply.tag)).toEqual({
    code: "JP",
    flag: "🇯🇵",
    country: "日本",
    ip: item.ip,
    tag: reply.tag,
  });
  setDesktopLocale("en-US");
  expect(describeLocation({ ...item, country: "us" }, "")).toMatchObject({
    country: "United States",
    flag: "🇺🇸",
  });
});

it("未解析地址与已解析但未知地区分别展示，不猜测国旗", () => {
  expect(describeLocation({ ...item, ip: "" }, "")).toMatchObject({
    ip: "IP 未解析",
    country: "未知地区",
    flag: "",
  });
  for (const country of ["", "private", "ZZ", "xx", "1!", "XA"]) {
    expect(describeLocation({ ...item, country }, "")).toMatchObject({
      ip: item.ip,
      flag: "",
      country: "未知地区",
    });
  }
});

it("仅在节点列表可见并更新时请求，快照和切换语言复用定位", async () => {
  const scope = effectScope();
  const state = shallowRef({ visible: false, nodes: [{ id: "a" }], tick: 0 });
  const load = vi.fn(async () => reply);
  const locate = scope.run(() =>
    useNodeLocations(() => (state.value.visible ? state.value.nodes : undefined), load),
  )!;
  expect(load).not.toHaveBeenCalled();
  state.value = { ...state.value, visible: true };
  await nextTick();
  for (let tick = 1; tick <= 10; tick++) {
    state.value = { ...state.value, tick };
    await nextTick();
  }
  expect(locate("a").country).toBe("日本");
  expect(locate("unknown").country).toBe("未知地区");
  setDesktopLocale("en-US");
  expect(locate("a").country).toBe("Japan");
  expect(load).toHaveBeenCalledTimes(1);
  state.value = { ...state.value, nodes: [{ id: "b" }] };
  await nextTick();
  expect(load).toHaveBeenCalledTimes(2);
  scope.stop();
});

it("忽略旧草稿的迟到响应，后端缺少定位接口时不阻塞节点表", async () => {
  const scope = effectScope();
  const nodes = shallowRef([{ id: "old" }]);
  let finish!: (value: NodeLocations) => void;
  const old = new Promise<NodeLocations>((resolve) => (finish = resolve));
  const load = vi
    .fn<() => Promise<NodeLocations>>()
    .mockReturnValueOnce(old)
    .mockResolvedValueOnce(reply)
    .mockRejectedValueOnce(new Error("HTTP 404"));
  const locate = scope.run(() => useNodeLocations(() => nodes.value, load))!;
  expect(locate("old").country).toBe("查询中…");
  nodes.value = [{ id: "a" }];
  await nextTick();
  finish({ ...reply, items: [{ ...item, country: "CN" }] });
  await nextTick();
  await nextTick();
  expect(locate("a").country).toBe("日本");
  nodes.value = [{ id: "b" }];
  await nextTick();
  await nextTick();
  await nextTick();
  expect(locate("b").country).toBe("未知地区");
  expect(locate("b").flag).toBe("");
  scope.stop();
});
