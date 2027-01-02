import { setDesktopLocale, type DesktopAiCliCatalog } from "@mistyberry/desktop-sdk";
import { afterEach, expect, it } from "vitest";
import {
  authState,
  updated,
  validEntry,
  withdrawals,
  type Plan,
  type Profile,
  type Server,
  type Snapshot,
} from "./profile";
import { t } from "./labels";

afterEach(() => setDesktopLocale("zh-CN"));

const server: Server = {
  name: "docs",
  targets: ["codex", "agy"],
  url: "https://example.invalid/mcp",
};
const profile: Profile = { schema: 1, skills: [], mcp: [server] };

it("keeps a separate draft and detects case-insensitive name collisions", () => {
  const next = updated(profile, "mcp", 0, { ...server, name: "new-name" });
  expect(profile.mcp[0]?.name).toBe("docs");
  expect(next.mcp[0]?.name).toBe("new-name");
  expect(updated(next, "mcp", 0).mcp).toEqual([]);
  expect(validEntry({ ...server, name: "DOCS" }, profile.mcp, -1)).toBe(t("duplicate"));
  expect(validEntry(server, profile.mcp, 0)).toBe("");
});

it("accepts only supported transports, arguments and credential references", () => {
  expect(validEntry({ ...server, bearerTokenEnv: "MCP_AUTH" }, [], -1)).toBe(t("badBearer"));
  expect(validEntry({ ...server, bearerTokenEnv: "MCP_AUTH", targets: ["codex"] }, [], -1)).toBe(
    "",
  );
  expect(validEntry({ ...server, url: "http://127.0.0.1:9888/mcp" }, [], -1)).toBe("");
  expect(validEntry({ ...server, url: "http://example.invalid/mcp" }, [], -1)).toBe(t("badUrl"));
  expect(validEntry({ ...server, url: "https://user:pass@example.invalid/mcp" }, [], -1)).toBe(
    t("badUrl"),
  );
  const stdio: Server = {
    name: "docs",
    targets: ["agy"],
    command: "/usr/local/bin/docs",
    args: ["--stdio"],
  };
  expect(validEntry(stdio, [], -1)).toBe("");
  expect(validEntry({ ...stdio, args: ["--api-key"] }, [], -1)).toBe(t("noSecrets"));
});

it("validates the selected engines before syncing skills or servers", () => {
  for (const id of ["opencode", "deepseek-harness", "cursor"] as const) {
    expect(validEntry({ ...server, targets: [id] }, [], -1)).toBe("");
    expect(validEntry({ ...server, targets: [id], bearerTokenEnv: "MCP_AUTH" }, [], -1)).toBe(
      t("badBearer"),
    );
  }
  expect(
    validEntry({ name: "tools", targets: ["deepseek-harness"], command: "tools" }, [], -1),
  ).toBe(t("deepSeekServer"));
  expect(
    validEntry(
      { name: "Read_Files", targets: ["opencode"], description: "read", body: "read" },
      [],
      -1,
    ),
  ).toBe(t("openCodeName"));
  expect(validEntry({ ...server, targets: [] }, [], -1)).toBe(t("pickTargets"));
});

it("lists each withdrawn managed skill once including previously unseen resources", () => {
  const state: Snapshot = {
    profile,
    version: "one",
    canWrite: true,
    engines: [
      {
        id: "codex",
        protocol: "app-server",
        features: [],
        skills: ".codex/skills",
        mcp: ".codex/config.toml",
        bearerTokenEnv: true,
      },
    ],
  };
  const plan: Plan = {
    changes: [],
    reviewId: "id",
    inventory: {
      skills: [".codex/skills/a/SKILL.md", ".codex/skills/a/assets/x.txt"],
      mcp: { codex: ["docs"], agy: ["old"] },
    },
  };
  expect(withdrawals(plan, state)).toEqual([
    { name: "a", target: "codex", kind: "skills" },
    { name: "old", target: "agy", kind: "mcp" },
  ]);
});

it("does not infer sign-in from executable presence or missing quota data", () => {
  expect(authState()).toBe("unknown");
  const empty = {
    loginRequired: false,
    quotas: [],
    accountType: null,
  } as unknown as DesktopAiCliCatalog;
  expect(authState(empty)).toBe("unknown");
  expect(authState({ ...empty, accountType: "pro" })).toBe("authenticated");
  expect(authState({ ...empty, accountType: "pro", loginRequired: true })).toBe("signIn");
  setDesktopLocale("en-US");
  expect(t("auth")).toBe("Authentication");
  expect(validEntry({ ...server, targets: [] }, [], -1)).toBe("Choose at least one target.");
});
