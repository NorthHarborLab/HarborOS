import { expect, type Page, test } from "@playwright/test";
import { readFileSync } from "node:fs";
import { aiManagementFixture, openAiManagement } from "./helpers/aiManagement";
import { json } from "./helpers/session";

const id = "72000000-0000-4000-8000-000000000001";
const videoFixture = readFileSync(new URL("./fixtures/media-playback.mp4", import.meta.url));
const imageFixture = readFileSync(new URL("./fixtures/image-preview.png", import.meta.url));
const mediaFields = [
  "requestId",
  "kind",
  "scene",
  "model",
  "provider",
  "status",
  "createdAt",
  "completedAt",
  "errorCode",
  "outputs",
  "usage",
  "cost",
];

async function mediaFixture(page: Page, outcome: "success" | "unknown" = "success") {
  const access = await aiManagementFixture(page, "playground");
  const writes: Array<Record<string, unknown>> = [];
  const content = { requests: 0, status: 200 };
  let polls = 0;
  await page.route("**/api/ai/models", (route) =>
    json(route, {
      items: [
        {
          id: "seedream.lite",
          enabled: true,
          capabilities: "ImageGeneration",
          source: "ai",
          protocol: "ark",
          provider: "volcengine",
          upstreamModel: "doubao-seedream-5-0-260128",
        },
        {
          id: "seedance",
          enabled: true,
          capabilities: "Video",
          source: "video",
          protocol: "ark",
          provider: "volcengine",
          upstreamModel: "doubao-seedance-2-5-260628",
        },
        {
          id: "seed3d",
          enabled: true,
          capabilities: "ThreeDGeneration",
          source: "3d",
          provider: "volcengine",
          upstreamModel: "doubao-seed3d-2-0-260328",
        },
      ],
    }),
  );
  await page.route("**/api/ai/media-tests**", async (route) => {
    const request = route.request();
    if (request.method() === "POST") {
      writes.push(request.postDataJSON() as Record<string, unknown>);
    } else polls += 1;
    const body = writes[0] ?? {
      kind: "video",
      model: "seedance",
      requestId: "72000000-0000-4000-8000-000000000002",
      scene: "ai.test.video-generation",
    };
    const kind = body.kind === "video" ? "video" : body.kind === "3d" ? "3d" : "image";
    const terminal = request.method() === "GET";
    return json(
      route,
      {
        item: {
          id,
          requestId: body.requestId,
          kind,
          scene: body.scene,
          model: kind === "video" ? "seedance" : "seedream.lite",
          provider: "volcengine",
          status: !terminal ? "pending" : outcome === "unknown" ? "unknown" : "succeeded",
          createdAt: "2026-10-18T02:00:00Z",
          completedAt: terminal ? "2026-10-18T02:00:03Z" : null,
          errorCode: terminal && outcome === "unknown" ? "media-provider-submission-unknown" : null,
          outputs:
            terminal && outcome === "success"
              ? [
                  {
                    type: kind,
                    url: `https://media.example.invalid/result.${kind === "video" ? "mp4" : kind === "3d" ? "glb" : "png"}`,
                  },
                ]
              : [],
          usage:
            terminal && outcome === "success"
              ? {
                  outputTokens: "100",
                  images: kind === "image" ? "1" : null,
                  videoSeconds: kind === "video" ? "4" : null,
                }
              : null,
          cost:
            terminal && outcome === "success"
              ? {
                  status: "calculated",
                  currency: "CNY",
                  amount: kind === "image" ? "0.22" : "0.007",
                  unit: kind === "image" ? "requests" : "output_tokens",
                  unitPrice: kind === "image" ? "0.22" : "70",
                  unitQuantity: kind === "image" ? "1" : "1000000",
                }
              : { status: "unknown" },
        },
        readableFields: mediaFields,
      },
      request.method() === "POST" ? 202 : 200,
    );
  });
  await page.route("**/api/ai/media-tests/*/outputs/*/content", async (route) => {
    content.requests += 1;
    if (content.status !== 200)
      return json(
        route,
        { code: "media-output-too-large", message: "视频文件超过预览大小限制" },
        content.status,
      );
    const image = writes[0]?.kind === "image";
    return route.fulfill({
      status: 200,
      contentType: image ? "image/png" : "video/mp4",
      headers: {
        "Content-Disposition": `inline; filename="media-test-${id}-0.${image ? "png" : "mp4"}"`,
      },
      body: image ? imageFixture : videoFixture,
    });
  });
  return {
    access,
    content,
    writes,
    get polls() {
      return polls;
    },
  };
}

test("image generation submits routed parameters and displays persisted cost", async ({ page }) => {
  const state = await mediaFixture(page);
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-image-generation").click();
  await expect(frame.getByTestId("media-size")).toHaveValue("2K");
  await expect(
    frame.getByTestId("test-model").locator('option[value="seedream.lite"]'),
  ).toHaveCount(1);
  await frame.getByTestId("test-message-input").fill("蓝色纸船，纯色背景");
  await frame.getByTestId("media-submit").click();
  await expect(frame.getByTestId("media-output-image")).toBeVisible();
  await expect(frame.getByTestId("media-output-image")).toHaveAttribute("src", /^blob:/);
  await expect
    .poll(() =>
      frame
        .getByTestId("media-output-image")
        .evaluate((element: HTMLImageElement) => element.naturalWidth),
    )
    .toBe(128);
  const downloaded = page.waitForEvent("download");
  await frame.getByTestId("media-output-download").click();
  const download = await downloaded;
  expect(download.suggestedFilename()).toBe(`media-test-${id}-0.png`);
  const downloadedPath = await download.path();
  expect(downloadedPath).not.toBeNull();
  expect(readFileSync(downloadedPath!)).toEqual(imageFixture);
  await expect(frame.getByTestId("media-cost")).toContainText("0.22");
  expect(state.writes).toHaveLength(1);
  expect(state.writes[0]).toMatchObject({
    kind: "image",
    scene: "ai.test.image-generation",
    model: "auto",
    size: "2K",
    prompt: "蓝色纸船，纯色背景",
  });
  expect(state.writes[0]).not.toHaveProperty("thinkingEnabled");
  expect(state.writes[0]).not.toHaveProperty("maxOutputTokens");
  expect(state.content.requests).toBe(1);
});

test("video generation uses asynchronous media protocol and previews result", async ({ page }) => {
  const state = await mediaFixture(page);
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-video-generation").click();
  await frame.getByTestId("media-resolution").selectOption("480p");
  await frame.getByTestId("media-duration").fill("4");
  await frame.getByTestId("test-message-input").fill("蓝色纸船在水面缓慢漂动");
  await frame.getByTestId("media-submit").click();
  await expect(frame.getByTestId("media-output-video")).toBeVisible();
  const video = frame.getByTestId("media-output-video");
  await expect(video).toHaveAttribute("src", /^blob:/);
  await expect
    .poll(() => video.evaluate((element: HTMLVideoElement) => element.readyState))
    .toBeGreaterThanOrEqual(2);
  await expect.poll(() => video.evaluate((element: HTMLVideoElement) => element.duration)).toBe(1);
  await video.click();
  await video.press("Space");
  await expect
    .poll(() => video.evaluate((element: HTMLVideoElement) => element.currentTime))
    .toBeGreaterThan(0);
  const downloaded = page.waitForEvent("download");
  await frame.getByTestId("media-output-download").click();
  const download = await downloaded;
  expect(download.suggestedFilename()).toBe(`media-test-${id}-0.mp4`);
  const downloadedPath = await download.path();
  expect(downloadedPath).not.toBeNull();
  expect(readFileSync(downloadedPath!)).toEqual(videoFixture);
  await expect(frame.getByTestId("media-cost")).toContainText("0.007");
  expect(state.writes).toHaveLength(1);
  expect(state.writes[0]).toMatchObject({
    kind: "video",
    scene: "ai.test.video-generation",
    resolution: "480p",
    duration: 4,
  });
  expect(state.writes[0]).not.toHaveProperty("size");
  expect(state.polls).toBeGreaterThan(0);
  expect(state.content.requests).toBe(1);
});

test("video preview failure can retry downloading without generating another video", async ({
  page,
}) => {
  const state = await mediaFixture(page);
  state.content.status = 413;
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-video-generation").click();
  await frame.getByTestId("test-message-input").fill("测试预览失败后的安全重试");
  await frame.getByTestId("media-submit").click();
  await expect(frame.getByTestId("media-output-error")).toBeVisible();
  await expect(frame.getByTestId("media-output-download")).toBeHidden();
  state.content.status = 200;
  await frame.getByTestId("media-output-retry").click();
  await expect(frame.getByTestId("media-output-video")).toHaveAttribute("src", /^blob:/);
  expect(state.writes).toHaveLength(1);
  expect(state.content.requests).toBe(2);
});

test("an existing generated video can be restored and downloaded without another submission", async ({
  page,
}) => {
  const state = await mediaFixture(page);
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-video-generation").click();
  await frame.getByTestId("media-restore-open").click();
  await frame.getByTestId("media-restore-id").fill(id);
  await frame.getByTestId("media-restore-submit").click();
  await expect(frame.getByTestId("media-output-video")).toHaveAttribute("src", /^blob:/);
  await expect(frame.getByTestId("media-output-download")).toBeEnabled();
  expect(state.writes).toHaveLength(0);
  expect(state.polls).toBe(1);
  expect(state.content.requests).toBe(1);
});

test("unknown media submission stops polling without resubmitting", async ({ page }) => {
  const state = await mediaFixture(page, "unknown");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-video-generation").click();
  await frame.getByTestId("test-message-input").fill("验证不确定提交不会自动重发");
  await frame.getByTestId("media-submit").click();
  await expect(frame.getByTestId("media-error")).toBeVisible();
  const polls = state.polls;
  await page.waitForTimeout(2_500);
  expect(state.polls).toBe(polls);
  expect(state.writes).toHaveLength(1);
});

test("media create permission is enforced before sending a request", async ({ page }) => {
  const state = await mediaFixture(page);
  state.access.permissions["ai.media-test"] = ["read"];
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-image-generation").click();
  await frame.getByTestId("test-message-input").fill("没有生成权限的测试");
  await expect(frame.getByTestId("media-submit")).toBeDisabled();
  expect(state.writes).toHaveLength(0);
});

test("3D generation submits the input image and opens the resulting model", async ({ page }) => {
  const state = await mediaFixture(page);
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-3d-generation").click();
  await frame.getByTestId("media-input-image-url").fill("https://media.example.invalid/boat.png");
  await frame.getByTestId("media-submit").click();
  await expect(frame.getByTestId("media-output-3d")).toHaveAttribute(
    "href",
    "https://media.example.invalid/result.glb",
  );
  expect(state.writes).toHaveLength(1);
  expect(state.writes[0]).toMatchObject({
    kind: "3d",
    scene: "ai.test.3d-generation",
    inputImageUrl: "https://media.example.invalid/boat.png",
  });
  expect(state.writes[0]).not.toHaveProperty("duration");
});

test("embedding generation displays numeric vectors and the server cost", async ({ page }) => {
  await aiManagementFixture(page, "playground");
  const writes: Array<Record<string, unknown>> = [];
  await page.route("**/api/ai/models", (route) =>
    json(route, {
      items: [
        {
          id: "embedding.vision",
          enabled: true,
          capabilities: "Embedding",
          source: "embedding",
          provider: "volcengine",
          embeddingProtocol: "ark-multimodal",
        },
      ],
    }),
  );
  await page.route("**/api/ai/embeddings", (route) => {
    writes.push(route.request().postDataJSON() as Record<string, unknown>);
    return json(route, {
      id,
      model: "embedding.vision",
      provider: "volcengine",
      dimensions: 1024,
      data: [
        { index: 0, dense: Array.from({ length: 1024 }, (_, index) => (index === 0 ? 1 : 0)) },
      ],
      usage: { inputTokens: "10", textTokens: "10", totalTokens: "10" },
      cost: { status: "calculated", currency: "CNY", amount: "0.000007" },
    });
  });
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-embedding").click();
  await frame.getByTestId("test-message-input").fill("一艘白色纸船");
  await frame.getByTestId("embedding-submit").click();
  await expect(frame.getByTestId("embedding-result")).toContainText("1024");
  await expect(frame.getByTestId("embedding-cost")).toContainText("0.000007");
  expect(writes).toHaveLength(1);
  expect(writes[0]).toMatchObject({
    model: "auto",
    scene: "ai.test.embedding",
    dimensions: 1024,
    parts: [{ type: "text", text: "一艘白色纸船" }],
  });
});

test("translation submits one user text with explicit language and no chat options", async ({
  page,
}) => {
  await aiManagementFixture(page, "playground");
  const writes: Array<Record<string, unknown>> = [];
  await page.route("**/api/ai/models", (route) =>
    json(route, {
      items: [
        {
          id: "seed.translation",
          enabled: true,
          capabilities: "Text, Translation",
          source: "ai",
          provider: "volcengine",
        },
      ],
    }),
  );
  await page.route("**/api/ai/completions", (route) => {
    writes.push(route.request().postDataJSON() as Record<string, unknown>);
    return json(route, {
      provider: "volcengine",
      model: "seed.translation",
      message: { role: "Assistant", parts: [{ type: "text", text: "Hello" }] },
      usage: { inputTokens: 2, outputTokens: 1, totalTokens: 3 },
      finishReason: "stop",
    });
  });
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-type-translation").click();
  await frame.getByTestId("test-translation-target").selectOption("en");
  await frame.getByTestId("test-message-input").fill("你好");
  await frame.getByTestId("translation-submit").click();
  await expect(frame.getByTestId("test-answer")).toContainText("Hello");
  expect(writes).toHaveLength(1);
  expect(writes[0]).toMatchObject({
    scene: "ai.test.translation",
    mode: "complete",
    requiredCapabilities: "Text, Translation",
    translation: { targetLanguage: "en" },
    messages: [{ role: "User", parts: [{ type: "text", text: "你好" }] }],
  });
  expect(writes[0]?.thinkingEnabled).not.toBe(true);
});
