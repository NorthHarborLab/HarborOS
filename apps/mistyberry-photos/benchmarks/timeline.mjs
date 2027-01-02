import { strict as assert } from "node:assert";
import { createRequire } from "node:module";
import { createServer } from "node:http";
import { mkdtemp, readFile, readdir, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { setTimeout as wait } from "node:timers/promises";
import { count, sources, filename, samples, thumbnails } from "./timeline-media.mjs";

const { chromium } = createRequire(new URL("../../../web/package.json", import.meta.url))(
  "@playwright/test",
);
const build = resolve(process.argv[2] ?? "apps/mistyberry-photos/web/dist");
const rounds = Number(process.argv[3] ?? 3);
assert(Number.isInteger(rounds) && rounds > 0 && rounds <= 10);
const index = await readFile(join(build, "index.html"));
const root = await mkdtemp(join(tmpdir(), "mistyberry-timeline-"));
let browser;
const report = { rounds: [] };

async function measure(cache, warm, items, round) {
  const pending = async () =>
    count -
    (
      await Promise.all(
        sources.map(async (source) => {
          try {
            return (await readdir(join(cache, source))).filter((f) => f.endsWith(".jpg")).length;
          } catch (e) {
            if (e.code === "ENOENT") return 0;
            throw e;
          }
        }),
      )
    ).reduce((a, b) => a + b, 0);
  const initial = await pending();
  assert.equal(initial, warm ? 0 : count);
  const keys = new Map(items.map((x, i) => [x.key, i]));
  const errors = [];
  const network = { thumbs: 0, bytes: 0, waiting: 0, peakPendingHttp: 0 };
  let opened = 0;
  const server = createServer(async (req, res) => {
    res.setHeader("Cache-Control", "no-store");
    try {
      const url = new URL(req.url, "http://127.0.0.1").pathname;
      if (url === "/favicon.ico") {
        res.writeHead(204);
        res.end();
        return;
      }
      if (url === "/") {
        res.setHeader("Content-Type", "text/html");
        res.end(
          "<style>body{margin:0}iframe{width:100%;height:100%;border:0}</style><body></body>",
        );
        return;
      }
      if (url === "/photos/index.html") {
        res.setHeader("Content-Type", "text/html");
        res.end(index);
        return;
      }
      if (/^\/photos\/assets\/[a-zA-Z0-9_.-]+\.(js|css)$/.test(url)) {
        res.setHeader("Content-Type", url.endsWith(".js") ? "text/javascript" : "text/css");
        res.end(await readFile(join(build, url.slice(8))));
        return;
      }
      const match = /^\/render\/(landscape|portrait)\/([a-f0-9]{64})\/thumb$/.exec(url);
      assert(match, "Unexpected browser path");
      const id = keys.get(match[2]);
      assert.equal(items[id]?.source, match[1]);
      const path = join(cache, match[1], filename(id));
      network.thumbs++;
      network.peakPendingHttp = Math.max(network.peakPendingHttp, ++opened);
      res.once("close", () => opened--);
      for (let n = 0; n < 3000 && !res.destroyed; n++) {
        try {
          const bytes = await readFile(path);
          network.bytes += bytes.length;
          res.setHeader("Content-Type", "image/jpeg");
          res.end(bytes);
          return;
        } catch (e) {
          if (e.code !== "ENOENT") throw e;
          if (!n) network.waiting++;
          await wait(10);
        }
      }
      if (!res.destroyed) throw Error("Timed out waiting for the requested thumbnail");
    } catch (e) {
      errors.push(e.message);
      res.writeHead(500);
      res.end();
    }
  });
  const page = await browser.newPage({
    viewport: { width: 1120, height: 710 },
    reducedMotion: "reduce",
  });
  page.on("pageerror", (e) => errors.push(e.message));
  try {
    await new Promise((ok, fail) => server.once("error", fail).listen(0, "127.0.0.1", ok));
    const host = "http://127.0.0.1:" + server.address().port;
    await page.goto(host);
    await page.evaluate(
      ({ items, sources }) => {
        const env = {
          hostOrigin: location.origin,
          instanceId: "photos",
          sessionId: "bench",
          generation: 1,
          locale: "zh-CN",
          theme: "dark",
          timeZone: "Asia/Shanghai",
        };
        window.bench = { pages: 0, keys: new Set(), unexpected: [], tickets: 0, counts: {} };
        window.addEventListener("message", ({ source, data: m, origin }) => {
          if (
            origin !== location.origin ||
            source !== document.querySelector("iframe")?.contentWindow ||
            m.kind !== "request"
          )
            return;
          const { method, params: p } = m;
          const stats = window.bench;
          let result = method === "ready" ? env : [];
          if (method === "appBackend.createStreamTicket") {
            if (!p.path.endsWith("/thumb")) stats.unexpected.push(p.path);
            result = {
              ticket: "test",
              directUrl: location.origin + p.path + "?v=" + ++stats.tickets,
              expiresAtMs: Date.now() + 60000,
            };
          }
          if (method === "appBackend.request") {
            let body = [];
            if (p.path === "/sources")
              body = sources.map((id) => ({
                id,
                root: "/fixtures/" + id,
                media: true,
                preview: true,
                derive: false,
                count: items.length / 2,
                completed: 1,
                expires: Date.now() + 999000,
              }));
            if (p.path === "/gallery") {
              const start = Number(p.query?.cursor || 0);
              stats.pages++;
              const rows = items.slice(start, start + 200).map((item) => {
                stats.keys.add(item.key);
                stats.counts[item.source] = (stats.counts[item.source] || 0) + 1;
                return {
                  ...item,
                  albums: [],
                  people: [],
                  tags: [],
                  detail: { rating: 0 },
                  favorite: false,
                  scanned: false,
                };
              });
              body = {
                items: rows,
                albums: [],
                skipped: 0,
                next: start + 200 >= items.length ? null : String(start + 200),
              };
            }
            if (p.path.startsWith("/media") || p.path.includes("/preview"))
              stats.unexpected.push(p.path);
            result = { status: 200, bodyText: JSON.stringify(body), headers: {} };
          }
          source.postMessage({ ...m, kind: "response", ok: true, result }, origin);
        });
        window.startApp = () => {
          const frame = document.createElement("iframe");
          frame.src = "/photos/index.html#desktop=" + encodeURIComponent(btoa(JSON.stringify(env)));
          window.begin = performance.now();
          document.body.replaceChildren(frame);
        };
      },
      { items, sources },
    );
    const heap = async () =>
      Math.round((await page.evaluate(() => performance.memory.usedJSHeapSize)) / 1048576);
    const baseline = await heap();
    const building = warm ? Promise.resolve(0) : thumbnails(root, cache);
    building.catch((e) => errors.push(e.message));
    await page.evaluate(() => window.startApp());
    await page.waitForFunction(() =>
      Array.from(
        document.querySelector("iframe").contentDocument.querySelectorAll(".tile img"),
      ).some((img) => img.naturalWidth),
    );
    const first = await page.evaluate(() => Math.round(performance.now() - begin));
    const backlogAtFirst = await pending();
    await page.waitForFunction(() => {
      const doc = document.querySelector("iframe").contentDocument;
      const main = doc.querySelector("main").getBoundingClientRect();
      const visible = Array.from(doc.querySelectorAll(".tile")).filter((el) => {
        const r = el.getBoundingClientRect();
        return r.bottom > main.top && r.top < main.bottom;
      });
      return visible.length > 0 && visible.every((el) => el.querySelector("img")?.naturalWidth);
    });
    const firstViewportMs = await page.evaluate(() => Math.round(performance.now() - begin));
    const frame = page.frameLocator("iframe");
    for (const unit of ["月", "年", "日"]) {
      await frame.getByRole("button", { name: unit, exact: true }).click();
      await frame.locator(".tile img").first().waitFor();
    }
    const timings = await page.evaluate(async (total) => {
      const doc = document.querySelector("iframe").contentDocument;
      const main = doc.querySelector("main");
      const sidebar = doc.querySelector("aside").getBoundingClientRect();
      const next = () => new Promise((resolve) => requestAnimationFrame(resolve));
      let peakHeap = 0,
        maxMounted = 0,
        peakIncomplete = 0;
      const snap = () => {
        const tiles = doc.querySelectorAll(".tile");
        maxMounted = Math.max(maxMounted, tiles.length);
        peakHeap = Math.max(peakHeap, performance.memory.usedJSHeapSize);
        peakIncomplete = Math.max(
          peakIncomplete,
          tiles.length -
            Array.from(tiles).filter((el) => el.querySelector("img")?.naturalWidth).length,
        );
      };
      const start = performance.now(),
        gaps = [];
      let last = start;
      while (true) {
        main.scrollTop = main.scrollHeight;
        const now = await next();
        if (now > last) gaps.push(now - last);
        last = now;
        snap();
        if (
          bench.keys.size === total &&
          Array.from(doc.querySelectorAll('.tile[aria-label="04999.jpg"] img')).filter(
            (img) => img.naturalWidth,
          ).length === 2
        )
          break;
        if (now - start > 90000) throw Error("Failed to reach last page");
      }
      const jumpMs = Math.round(performance.now() - start);
      const frames = [];
      for (let i = 0; i < 120; i++) {
        main.scrollTop -= 36;
        const now = await next();
        frames.push(now - last);
        last = now;
        snap();
      }
      const p95 = (list) =>
        Math.round(list.sort((a, b) => a - b)[Math.ceil(list.length * 0.95) - 1] * 10) / 10;
      return {
        pages: bench.pages,
        unique: bench.keys.size,
        counts: bench.counts,
        unexpected: bench.unexpected.length,
        tickets: bench.tickets,
        maxMounted,
        peakIncomplete,
        jumpMs,
        jumpGapP95: p95(gaps),
        scrollGapP95: p95(frames),
        slowFrames: frames.filter((x) => x > 50).length,
        peakHeapMiB: Math.round(peakHeap / 1048576),
        horizontal: main.scrollWidth - main.clientWidth,
        sidebarMoved: doc.querySelector("aside").getBoundingClientRect().top !== sidebar.top,
      };
    }, count);
    const buildMs = await building;
    const tail = await pending();
    assert.equal(tail, 0);
    assert.equal(timings.pages, count / 200);
    assert.equal(timings.unique, count);
    for (const name of sources) assert.equal(timings.counts[name], count / 2);
    assert.equal(timings.horizontal, 0);
    assert.equal(timings.sidebarMoved, false);
    assert.equal(timings.unexpected, 0);
    assert(timings.maxMounted < 200);
    assert.deepEqual(errors, []);
    return {
      round,
      mode: warm ? "warm" : "cold",
      firstMs: first,
      firstViewportMs,
      buildMs,
      backlog: [initial, backlogAtFirst, tail],
      baselineHeapMiB: baseline,
      endHeapMiB: await heap(),
      ...timings,
      ...network,
    };
  } finally {
    await page.close();
    server.closeAllConnections();
    server.close();
  }
}
try {
  const { items, metrics } = await samples(root);
  report.fixtures = metrics;
  browser = await chromium.launch({
    executablePath: process.env.CHROME_EXECUTABLE_PATH || "/opt/google/chrome/chrome",
    args: ["--enable-precise-memory-info"],
  });
  report.browser = browser.version();
  for (let i = 1; i <= rounds; i++) {
    const cache = join(root, "cache-" + i);
    for (const warm of [false, true]) {
      const metrics = await measure(cache, warm, items, i);
      report.rounds.push(metrics);
      console.error(i, metrics.mode, metrics.firstMs, metrics.jumpMs, metrics.scrollGapP95);
    }
    await rm(cache, { recursive: true, force: true });
  }
  console.log(JSON.stringify(report, null, 2));
} finally {
  await browser?.close();
  await rm(root, { recursive: true, force: true });
}
