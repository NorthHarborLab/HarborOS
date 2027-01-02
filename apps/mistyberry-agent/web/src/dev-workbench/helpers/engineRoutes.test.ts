import { expect, it } from "vitest";
import { routeOf, selectRoute } from "./engineRoutes";

it.each(["opencode", "deepseek-harness", "cursor"] as const)(
  "keeps %s on its native route",
  (engine) => {
    const route = selectRoute(engine);
    expect(route.engine).toBe(engine);
    expect(routeOf(route)).toBe(engine);
    expect(route.apiMode).toBeUndefined();
    expect(route.mode).toBe(engine === "deepseek-harness" ? "default" : "plan");
  },
);

it("keeps raw API calls separate from coding assistants", () => {
  for (const mode of ["direct", "assistant"] as const) {
    const params = selectRoute(mode);
    expect(params.engine).toBe("custom");
    expect(routeOf(params)).toBe(mode);
  }
});
