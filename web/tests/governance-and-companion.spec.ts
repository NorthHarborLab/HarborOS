import { expect, test } from "@playwright/test";
import { fixtureCatalog, installSession, installSessionRoutes, json, primary } from "./helpers/session";

test("governance center supports AI settlement, dissent, break-glass ceremony, and forge builds", async ({
  page,
}) => {
  await installSession(page);
  await page.addInitScript(() => {
    (window as { __MISTYBERRY_TEST_TIMELOCK_SECONDS__?: number }).__MISTYBERRY_TEST_TIMELOCK_SECONDS__ = 1;
  });

  const recordedCalls: Array<{ path: string; method: string; body: unknown }> = [];
  const state = {
    settled: [] as Array<{ id: string; cost: string }>,
    dissents: [
      {
        id: "d-1",
        actorUsername: "admin",
        target: "pkg:demo",
        detail: "Initial risk review: hold release until backup verified",
        createdAtMs: Date.now() - 60_000,
        entryHash: "a".repeat(64),
      },
    ],
    forgeBuilds: [
      {
        id: "fg-1",
        appId: "demo-forge-app",
        version: "0.2.0",
        sourcePath: "/srv/forge/demo",
        status: "verified_pending_approval",
        consentTicketId: "ct-99",
        packageSha256: null as string | null,
        previousVersion: null as string | null,
        verificationLog: "bwrap --unshare-net verification passed",
        errorCode: null as string | null,
        requestedByUsername: "admin",
        createdAtMs: Date.now() - 30_000,
        updatedAtMs: Date.now() - 30_000,
      },
    ],
    timeLockConsumed: false,
  };

  await page.route("**/api/auth/me", (route) =>
    json(route, {
      ...primary,
      isAdmin: true,
      allowSudo: true,
      sudoActive: true,
      sudoExpiresAtMs: Date.now() + 600_000,
      totpEnabled: false,
      allowedAppIds: [],
    }),
  );
  await page.route("**/api/governance/overview", (route) =>
    json(route, {
      pendingCount: 1,
      unresolvedCount: 1,
      unconfirmedAiCount: 1,
      operations: [
        {
          consentId: "c-100",
          requestedByAccountId: 1,
          requestedByUsername: "admin",
          operationKind: "forge.install",
          title: "Install demo forge",
          targetVersion: "demo-forge-app@0.2.0",
          inputDigest: "b".repeat(64),
          costMicros: 0,
          status: "pending",
          reversible: true,
          recoveryBoundary: "Can roll back via package catalog",
          createdAtMs: Date.now() - 10_000,
          expiresAtMs: Date.now() + 600_000,
          journal: [],
        },
      ],
      unconfirmedAi: [
        {
          invocationId: "ai-42",
          accountId: 1,
          callerSource: "app:mistyberry-agent",
          modelLogicalName: "gpt-reasoner",
          meter: "tokens",
          costDecimal: "0.125",
          createdAtMs: Date.now() - 5_000,
          dispatched: true,
        },
      ],
      timeLocks: [
        {
          id: "lk-77",
          operationKind: "service.restart",
          operationDigest: "c".repeat(64),
          reason: "Emergency restart",
          status: state.timeLockConsumed ? "consumed" : "cooling_off",
          createdAtMs: Date.now() - 5_000,
          unlocksAtMs: Date.now() + 180_000,
          expiresAtMs: Date.now() + 900_000,
        },
      ],
      delegations: [],
    }),
  );
  await page.route("**/api/system/ai/budgets/*/settlement", (route) => {
    const body = route.request().postDataJSON() as { cost: string };
    const id = route.request().url().split("/").at(-2) ?? "";
    state.settled.push({ id, cost: body.cost });
    recordedCalls.push({ path: route.request().url(), method: "PUT", body });
    return route.fulfill({ status: 204 });
  });
  await page.route("**/api/governance/audit/dissent**", (route) => {
    if (route.request().method() === "POST") {
      const body = route.request().postDataJSON() as {
        target: string;
        summary: string;
        detail: string;
      };
      state.dissents.unshift({
        id: `d-${state.dissents.length + 1}`,
        actorUsername: "admin",
        target: body.target,
        detail: `${body.summary}: ${body.detail}`,
        createdAtMs: Date.now(),
        entryHash: "d".repeat(64),
      });
      return json(route, { eventId: "d-new", entryKind: "dissenting_opinion" }, 201);
    }
    return json(route, { items: state.dissents });
  });
  await page.route("**/api/governance/timelocks/consume", (route) => {
    const body = route.request().postDataJSON() as Record<string, unknown>;
    recordedCalls.push({ path: "/api/governance/timelocks/consume", method: "POST", body });
    state.timeLockConsumed = true;
    return json(route, {
      timeLockId: "lk-77",
      allowed: true,
      breakGlassUsed: true,
      remainingSeconds: 0,
      status: "consumed",
      auditEventId: "evt-bg-1",
    });
  });
  await page.route("**/api/governance/forge/builds**", (route) =>
    json(route, { items: state.forgeBuilds }),
  );
  await page.route("**/api/governance/forge/builds/fg-1/sign-and-install", (route) => {
    const first = state.forgeBuilds[0];
    if (first) {
      first.status = "installed";
      first.packageSha256 = "e".repeat(64);
    }
    return json(route, first ?? {});
  });

  await page.goto("/");
  await page.getByTestId("sudo-taskbar-button").click({ button: "right" });
  await expect(page.getByTestId("governance-center-modal")).toBeVisible();
  await expect(page.getByTestId("gov-pending-c-100")).toBeVisible();
  await expect(page.getByTestId("governance-taskbar-badge")).toHaveText("2");
  await expect(page.getByTestId("sudo-taskbar-indicator")).toBeVisible();

  // Direct AI settlement
  await page.getByTestId("gov-nav-unresolved").click();
  await page.getByTestId("gov-ai-cost-ai-42").fill("0");
  await page.getByTestId("gov-ai-settle-ai-42").click();
  await expect.poll(() => state.settled.length).toBe(1);
  expect(state.settled[0]).toEqual({ id: "ai-42", cost: "0" });

  // Dissent viewer & submission
  await page.getByTestId("gov-nav-timelocks").click();
  await expect(page.getByTestId("gov-dissent-item-d-1")).toBeVisible();
  await page.getByTestId("gov-dissent-target").fill("pkg:mistyberry-agent");
  await page.getByTestId("gov-dissent-summary").fill("Upgrade pause");
  await page.getByTestId("gov-dissent-detail").fill("Hold upgrade pending integration test sign-off");
  await page.getByTestId("gov-dissent-submit").click();
  await expect(page.getByTestId("gov-dissent-item-d-2")).toBeVisible();

  // Ulysses break-glass ceremony: rejects short/gibberish reason, waits for countdown, accepts valid submission
  await page.getByTestId("gov-bg-toggle-lk-77").click();
  await page.getByTestId("gov-bg-token").fill("tok-xyz");
  await page.getByTestId("gov-bg-code").fill("BREAK-GLASS:lk-77");
  await page.getByTestId("gov-bg-reason").fill("a".repeat(50));
  await page.waitForTimeout(1200);
  await expect(page.getByTestId("gov-bg-submit")).toBeDisabled();
  await page
    .getByTestId("gov-bg-reason")
    .fill("Production outage mitigation with verified snapshot rollback plan 2026-12-28");
  await expect(page.getByTestId("gov-bg-submit")).toBeEnabled();
  await page.getByTestId("gov-bg-submit").click();
  await expect
    .poll(() => recordedCalls.some((c) => c.path === "/api/governance/timelocks/consume"))
    .toBe(true);

  // Forge Builds review & sign-and-install
  await page.getByTestId("gov-nav-forge").click();
  await expect(page.getByTestId("gov-forge-build-fg-1")).toBeVisible();
  await page.getByTestId("gov-forge-install-fg-1").click();
  await expect(page.getByTestId("gov-forge-rollback-fg-1")).toBeVisible();
});

test("mica overlay host renders photo and diff rich cards and handles drag-drop references", async ({
  page,
}) => {
  await installSession(page);
  const decisions: Array<{ id: string; decision: string }> = [];

  await page.route("**/api/desktop/companion/snapshot", (route) =>
    json(route, {
      state: {
        appId: "mistyberry-mind",
        status: "attention",
        summary: "Two proposals ready",
        updatedAtMs: Date.now(),
      },
      proposals: [
        {
          proposalId: "p-photos",
          appId: "mistyberry-photos",
          dedupeKey: "k-photos",
          kind: "discovery",
          title: "Summer beach album",
          summary: "Found matching trip photos",
          actionPayloadJson: JSON.stringify({
            cardType: "photos",
            items: [
              { id: "img-1", title: "Beach", thumbnailUrl: "/api/desktop/inbox" },
            ],
          }),
          status: "pending",
          createdAtMs: Date.now(),
          expiresAtMs: Date.now() + 600_000,
        },
        {
          proposalId: "p-diff",
          appId: "mistyberry-agent",
          dedupeKey: "k-diff",
          kind: "proposal",
          title: "Dispatch worktree diff",
          summary: "Ready for review",
          actionPayloadJson: JSON.stringify({
            cardType: "diff",
            title: "mistyberry-dispatch/dsp_1",
            baseCommit: "abcdef1234567890",
            changedFilesCount: 2,
            insertions: 18,
            deletions: 4,
            diffStat: "src/index.ts | 22 ++++++++++++++++++----",
            sandboxVerified: true,
          }),
          status: "pending",
          createdAtMs: Date.now(),
          expiresAtMs: Date.now() + 600_000,
        },
      ],
      pendingApprovalCount: 0,
      unresolvedOperationCount: 0,
    }),
  );
  await page.route("**/api/desktop/companion/proposals/*/decide", (route) => {
    const id = route.request().url().split("/").at(-2) ?? "";
    const body = route.request().postDataJSON() as { decision: string };
    decisions.push({ id, decision: body.decision });
    return json(route, { ok: true });
  });

  await page.goto("/");
  await page.getByTestId("companion-capsule").click();
  await expect(page.getByTestId("mica-overlay-host")).toBeVisible();
  await expect(page.getByTestId("proposal-rich-photos")).toBeVisible();
  await expect(page.getByTestId("proposal-rich-diff")).toBeVisible();

  // Drag-drop reference chip
  await page.getByTestId("overlay-drop-zone").evaluate((zone) => {
    const dt = new DataTransfer();
    dt.setData(
      "application/x-mistyberry-ref",
      JSON.stringify({ kind: "file", id: "ref-1", label: "README.md", path: "/srv/README.md" }),
    );
    zone.dispatchEvent(new DragEvent("drop", { bubbles: true, cancelable: true, dataTransfer: dt }));
  });
  await expect(page.getByTestId("overlay-ref-chip")).toHaveCount(1);
  await expect(page.getByTestId("overlay-ref-chip")).toContainText("README.md");
  await page.getByTestId("overlay-ref-remove-ref-1").click();
  await expect(page.getByTestId("overlay-ref-chip")).toHaveCount(0);

  await page.getByTestId("proposal-accept-p-diff").click();
  await expect.poll(() => decisions.length).toBe(1);
  expect(decisions[0]).toEqual({ id: "p-diff", decision: "accept" });
});

test("主脑窗口隐藏底部工作条，最小化和关闭时保留草稿与折叠状态", async ({ page }) => {
  await page.addInitScript(() => {
    if (window === window.top) sessionStorage.setItem("mistyberry-desktop-session", "browser-fixture");
  });
  await installSessionRoutes(page);
  const app = { ...fixtureCatalog.apps[0]!, id: "mistyberry-mind", name: "主脑" };
  await page.route(/\/api\/desktop\/(?:presence|companion\/snapshot)/, (route) =>
    json(route, { items: [] }),
  );
  await page.route(/\/api\/(?:desktop\/catalog|identity\/auth\/desktop-catalog)/, (route) =>
    json(route, { apps: [app] }),
  );
  await page.route("**/api/auth/me", (route) =>
    json(route, { ...primary, isAdmin: false, allowSudo: false, allowedAppIds: [app.id] }),
  );
  await page.route("**/api/apps/mistyberry-mind/overview**", (route) =>
    json(route, { persona: { brainCoreMode: "offline", voiceEnabled: false }, modulators: [], turns: [] }),
  );
  await page.route(app.entryUrl, (route) =>
    route.fulfill({ contentType: "text/html", body: "<title>MistyBerry Mind</title>" }),
  );
  await page.goto("/");
  const hud = page.getByTestId("companion-voice-hud");
  const input = page.getByTestId("companion-hud-input");
  const task = page.locator('.task-app[aria-label="主脑"]');
  const win = page.locator('.desktop-window[aria-label="主脑"]');
  await input.fill("保留未发送草稿");
  await page.getByTestId("companion-hud-open-studio").click();
  await expect(win).toBeVisible();
  await expect(hud).toBeHidden();
  await task.click();
  await expect(input).toHaveValue("保留未发送草稿");
  await page.getByTestId("companion-hud-collapse").click();
  await expect(page.getByTestId("companion-hud-expand")).toBeVisible();
  await task.click();
  await expect(win).toBeVisible();
  await expect(hud).toBeHidden();
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect(page.getByTestId("companion-hud-expand")).toBeVisible();
  await page.getByTestId("companion-hud-expand").click();
  await expect(input).toHaveValue("保留未发送草稿");
  await expect(task).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: app.name }).click();
  await expect(win).toBeVisible();
  await expect(hud).toBeHidden();
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect(input).toHaveValue("保留未发送草稿");
  expect((await page.pageErrors()).map((error) => error.message)).toEqual([]);
});
