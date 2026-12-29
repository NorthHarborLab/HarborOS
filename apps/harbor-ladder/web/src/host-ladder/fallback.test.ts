import { expect, it } from "vitest";
import {
  allowsDirect,
  bindingPolicy,
  failureMode,
  type RoutedBinding,
  type RoutedPolicy,
} from "./fallback";

function policy(binding: RoutedBinding): RoutedPolicy {
  return {
    settings: {
      tun: true,
      ipv6: false,
      dns: true,
      fakeIp: true,
      mixedPort: 20171,
      resolver: "1.1.1.1",
      outbound: "Auto",
      exclusions: [],
    },
    bindings: [binding],
    groups: [],
    rules: [],
  };
}

it("旧草稿拒绝全失效直连，只有显式许可才提示直连风险", () => {
  const app: RoutedBinding = { name: "Browser", path: "/browser", outbound: "JP" };
  const current = policy(app);
  expect(failureMode(current, app)).toBe("reject");
  expect(allowsDirect(current)).toBe(false);
  app.fallback = "group";
  app.allFailed = "direct";
  expect(allowsDirect(current)).toBe(true);
  expect(bindingPolicy(current, app.path)).toBe("仅切换到组内节点 · 允许直连");
  app.outbound = "REJECT";
  expect(allowsDirect(current)).toBe(false);
  expect(bindingPolicy(current, app.path)).toBe("");
});

it("锁定节点覆盖全局和本地直连许可，解锁后才允许继承全局设置", () => {
  const app: RoutedBinding = {
    name: "Browser",
    path: "/browser",
    outbound: "expired",
    fallback: "locked",
    allFailed: "direct",
  };
  const current = policy(app);
  expect(allowsDirect(current)).toBe(false);
  current.settings.allFailed = "direct";
  expect(failureMode(current, app)).toBe("reject");
  expect(bindingPolicy(current, app.path)).toBe("锁定此节点，断线即拒绝");
  app.fallback = "auto";
  app.allFailed = "inherit";
  expect(failureMode(current, app)).toBe("direct");
  app.allFailed = "reject";
  expect(failureMode(current, app)).toBe("reject");
});
