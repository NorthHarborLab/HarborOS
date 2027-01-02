// Run after build-mbpkg.sh. Keep the kernel, account data and Git fixture isolated.
import { verifyHarness } from "./harness.mjs";
import { createHash, randomUUID } from "node:crypto";
import assert from "node:assert/strict";
import { spawn, spawnSync, execFileSync } from "node:child_process";
import { createServer, request } from "node:http";
import { once } from "node:events";
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { setTimeout as delay } from "node:timers/promises";

const root = resolve(import.meta.dirname, "..");
mkdirSync(root + "/.local", { recursive: true });
const tmp = mkdtempSync(root + "/.local/test-");
const cwd = tmp + "/repo";
const app = tmp + "/app.sock";
const sdk = tmp + "/sdk.sock";
const executable = resolve(process.argv[2] || root + "/stage/server/linux-x64/mistyberry-agent-server");
const workspace = {
  id: "w",
  rootPath: cwd,
  name: "demo",
  ownerAccountId: "1",
  createdAtMs: 1,
  updatedAtMs: 1,
};
const workspaces = [workspace];
const actions = [];
const chats = [];
const tasks = new Map();
const expiredId = "6".repeat(32);
let revokeAfterTree = false;
let interruptStarted;
const interrupted = new Promise((ready) => {
  interruptStarted = ready;
});
let version = 1;
let readOnlyRequests = 0;
const controls = [];
let interaction;
const handshake = Promise.withResolvers();
const sendHeaders = Promise.withResolvers();
const sendReply = Promise.withResolvers();
const server = createServer(async (req, res) => {
  const url = new URL(req.url, "http://sdk");
  const path = url.pathname.slice("/sdk/v1".length);
  assert.equal(req.headers.authorization, "Bearer test");
  let raw = "";
  for await (const data of req) raw += data;
  const body = JSON.parse(raw || "{}");
  const json = (value) => {
    res.setHeader("content-type", "application/json");
    res.end(JSON.stringify(value));
  };
  actions.push(path);
  switch (path) {
    case "/services/mistyberry-browser/dev-verify/review": {
      assert.equal(req.headers["x-mistyberry-trace-id"], "page-test");
      assert.equal(body.runId, undefined);
      assert.equal(body.workspaceId, "w");
      return json({runId:randomUUID().replaceAll("-",""),expires:Date.now()+60000});
    }
    case "/services/mistyberry-browser/dev-verify/run": {
      assert.equal(req.headers["x-mistyberry-trace-id"], "page-test");
      assert.equal(body.workspaceId, "w");
      assert.equal(body.port, 5173);
      assert.match(body.runId, /^[a-f0-9]{32}$/);
      assert.equal(body.sessionId, undefined);
      if (body.path === "/slow") {
        await delay(750);
      }
      return json({runId:body.runId,workspaceId:"w", code:"ok",elapsedMs:100,network:{errors:0,blocked:1,bytes:512,requests:3},
        console:{errors:0,warnings:1}, before:"only-ephemeral",after:"only-ephemeral",
        results:body.steps.map(()=>({code:"ok",elapsedMs:10})),secret:"not-stored"});
    }
    case "/tickets/issue":
      if (req.headers["x-mistyberry-trace-id"] === "check-test") {
        assert.equal(body.allowedTools.length, 1);
        assert.equal(body.allowedTools[0], JSON.parse(body.scopeJson).purpose);
        assert.match(JSON.parse(body.scopeJson).argumentDigest, /^[0-9a-f]{64}$/);
        assert.equal(body.maxCalls, 1);
        return json({ ...body, ticketId: "check", signedToken: "check-ticket", expiresAtMs: Date.now() + 120000 });
      }
      assert.equal(req.headers["x-mistyberry-trace-id"], "photos-test");
      assert.deepEqual(body.allowedTools, ["media.search"]);
      assert.equal(JSON.parse(body.scopeJson).purpose, "media.search");
      assert.match(JSON.parse(body.scopeJson).argumentDigest, /^[a-f0-9]{64}$/);
      assert.equal(body.maxCalls, 1);
      assert.equal(body.ttlSeconds, 120);
      assert.match(body.batchId, /^photos-[a-f0-9]{32}$/);
      return json({
        ticketId: "photos-ticket",
        batchId: body.batchId,
        signedToken: "test-signature",
        allowedTools: body.allowedTools,
        scopeJson: body.scopeJson,
        maxCalls: 1,
        expiresAtMs: Date.now() + (body.batchId === "photos-" + expiredId ? -1 : 120000),
      });
    case "/mcp/rpc":
      if (req.headers["x-mistyberry-trace-id"] === "check-test") {
        assert.equal(req.headers["x-mistyberry-mcp-ticket"], "check-ticket");
        assert.ok(["files.search", "files.stat", "files.locate", "tasks.get"].includes(body.params.name));
        return json({
          jsonrpc: "2.0",
          id: body.id,
          result: { content: [{ type: "text", text: JSON.stringify({ name: body.params.name }) }] },
        });
      }
      assert.equal(req.headers["x-mistyberry-trace-id"], "photos-test");
      assert.equal(req.headers["x-mistyberry-mcp-ticket"], "test-signature");
      assert.equal(body.method, "tools/call");
      assert.equal(body.params.name, "media.search");
      assert.equal(body.params.arguments.provider, "mistyberry-photos");
      if (body.params.arguments.query === "denied") {
        return json({
          jsonrpc: "2.0",
          id: body.id,
          error: {
            code: -32001,
            message: "MCP tool call denied",
            errorCode: "access_denied",
          },
        });
      }
      if (body.params.arguments.query === "restart") {
        interruptStarted();
        return;
      }
      if (body.params.arguments.query === "cancel") await delay(600);
      else assert.deepEqual(body.params.arguments, { provider: "mistyberry-photos", query: "旅行" });
      return json({
        jsonrpc: "2.0",
        id: body.id,
        result: {
          content: [{ type: "text", text: JSON.stringify({ reference: "a".repeat(32) }) }],
        },
      });
    case "/workspaces":
      if (req.method === "GET") return json({ items: workspaces });
      if (body.rootPath === cwd) return json(workspace);
      assert.ok(body.rootPath.startsWith(cwd + "-agent-"));
      if (body.rootPath.includes("-agent-dispatch-")) {
        const id = "dsp_tree_" + workspaces.length;
        workspaces.push({ ...workspace, id, rootPath: body.rootPath });
        return json(workspaces.at(-1));
      }
      workspaces.push({ ...workspace, id: "tree", rootPath: body.rootPath });
      return json(workspaces.at(-1));
    case "/ai/cli-engines":
      return json({ items: [{ engine: "codex", available: true, displayName: "Codex" }] });
    case "/ai/models":
      return json({
        items: [
          {
            logicalName: "model",
            inputModalities: ["text","image"],
            upstreamModel: "up",
            providerName: "test",
            protocol: "test",
            isDefault: true,
            inputPricePer1M: "0",
            outputPricePer1M: "0",
          },
        ],
      });
    case "/ai/chat/stream": {
      assert.equal(req.headers["x-mistyberry-trace-id"], "model-test");
      chats.push(body);
      res.setHeader("content-type", "text/event-stream");
      const emit = (chunk) => res.write("data: " + JSON.stringify(chunk) + "\n\n");
      const last = body.messages.at(-1);
      if (last.content === "partial" || last.content === "upstream error") {
        emit({delta:"partial content"});
        if (last.content === "upstream error") emit({done:true, finishReason:"error"});
        return res.end();
      }
      if (last.content === "wait") {
        emit({ delta: "waiting" });
        return;
      }
      if (last.content === "exhaust tools" || last.toolCallId?.startsWith("loop")) {
        emit({toolCalls:[{id:"loop"+body.messages.length,name:"read_file",argumentsJson:'{"path":"demo.md"}'}]});
      } else if (last.content === "test python" || last.content === "test node") {
        const python = last.content === "test python";
        emit({toolCalls:[{id:"test",name:"run_tests",argumentsJson:JSON.stringify({
          runner:python?"python":"node",files:[python?"verify.py":"verify.cjs"]
        })}]});
      } else if (last.content.includes("Objective: continue")) {
        emit({delta:"Initial analysis\n[MISTYBERRY_NEXT]"});
      } else if (last.content === "unexpected tool" || (body.tools && last.role === "user")) {
        emit({ toolCalls: [{ id: "r", name: "read_file", argumentsJson: '{"path":"demo.md"}' }] });
      } else if (last.toolCallId === "r") {
        emit({
          toolCalls: [
            { id: "w", name: "apply_patch", argumentsJson: JSON.stringify({path:"demo.md",before:last.content,after:"edited"}) },
          ],
        });
      } else {
        emit({ delta: "hello " });
        await delay(60);
        emit({ delta: "world" });
      }
      emit({ done: true, promptTokens: 14, completionTokens: 3 });
      return res.end();
    }
    case "/ai/cli/codex": {
      assert.equal(body.workspaceId, "w");
      if (body.action === "tools") return json({data:{items:[{name:"docs/lookup",revision:"v1",description:"Lookup"}]}});
      const entry = {externalId:"native-id",title:"Local history"};
      if (body.action === "archive" || body.action === "unarchive") {
        assert.equal(body.threadId, entry.externalId);
        assert.equal(body.revision,"preview1");
        return json({data:{}});
      }
      if (body.action === "list" || body.action === "archived") return json({data:{items:[entry],canLoad:true,canFork:true}});
      if (body.action === "read" || body.action === "fork") {
        assert.equal(body.threadId, entry.externalId);
        if (body.action === "fork") {
          assert.equal(body.throughTurnId, "first");
          entry.externalId = "fork-id";
        }
        return json({data:{entry,revision:"preview1",messages:[{role:"user",text:"Original prompt",turnId:"first"}]}});
      }
      assert.equal(body.controlId, interaction.id);
      controls.push(body.action);
      if (body.action === "steer") {
        assert.equal(body.text, "More details");
        interaction.emit({kind:"approval",content:JSON.stringify({approvalId:"a1",kind:"codex",command:"git status"})});
      } else if (body.action === "approve") {
        assert.equal(body.requestId,"a1");
        interaction.emit({kind:"question",content:JSON.stringify({type:"dev.input.requested",inputId:"f".repeat(32),questions:[]})});
      } else if (body.action === "answer") {
        assert.deepEqual(body.answers,[["private answer"]]);
      } else if (body.action === "interrupt") {
        interaction.emit({kind:"interrupted"});
        interaction.emit({kind:"done",done:true});
        interaction.res.end();
      } else throw Error(body.action);
      return json({data:{}});
    }
    case "/ai/cli/turns/stream": {
      assert.ok(workspaces.some((w) => w.id === body.workspaceId));
      assert.equal(body.executionMode, "workspace");
      if (body.scene === "mistyberry-agent-dispatch" && body.mode === "plan") {
        readOnlyRequests++;
        assert.equal(req.headers["x-mistyberry-trace-id"], "dispatch-create");
        assert.equal(req.headers["x-mistyberry-delegated-task-token"], undefined);
        if (body.prompt === "budget denied") {
          res.statusCode = 403;
          return json({ code: "ai_budget_required", message: "private-budget-error" });
        }
        if (body.prompt === "read only check") {
          handshake.resolve();
          await sendHeaders.promise;
          res.setHeader("content-type", "text/event-stream");
          res.write(": started\n\n");
          await sendReply.promise;
        }
        if (body.prompt === "workspace change") {
          writeFileSync(cwd + "/unplanned.md", "unexpected");
        }
      }
      if (!res.headersSent) res.setHeader("content-type", "text/event-stream");
      const emit = (evt) => res.write("data: " + JSON.stringify(evt) + "\n\n");
      const extId = body.externalSessionId || body.engine + "-ext-1";
      emit({ kind: "session", externalSessionId: extId });
      if (body.prompt.endsWith("live coding")) {
        assert.match(body.controlId,/^[a-f0-9]{32}$/);
        assert.match(body.prompt,/docs\/lookup/);
        interaction = {id:body.controlId, emit, res};
        emit({kind:"activity",toolName:"turn/diff/updated",content:JSON.stringify({method:"turn/diff/updated",detail:"+ change"})});
        return;
      }
      emit({ kind: "thinking", content: "plan " + body.engine });
      emit({ kind: "assistant", content: "cli:" + body.engine + ":" + extId });
      emit({ kind: "tool", content: "checked", toolName: "read" });
      if (body.scene === "mistyberry-agent-dispatch") {
        const target = workspaces.find((w) => w.id === body.workspaceId);
        if (target && target.rootPath.includes("-agent-dispatch-")) {
          writeFileSync(target.rootPath + "/dispatch-note.md", "dispatch change\n");
        }
      }
      emit({ kind: "done", externalSessionId: extId, promptTokens: 4, completionTokens: 6, done: true });
      return res.end();
    }
    case "/workspaces/w/tree":
      if (revokeAfterTree) {
        revokeAfterTree = false;
        workspaces.shift();
      }
      return json({
        workspaceId: "w",
        relativePath: "",
        items: [
          {
            name: "demo.md",
            relativePath: "demo.md",
            sizeBytes: 6,
            isDirectory: false,
            modifiedAtMs: 1,
          },
        ],
      });
    case "/workspaces/w/locks":
      actions.push(body.action);
      return json({
        lockToken: "lease",
        ownerTag: "test",
        holderAppId: "mistyberry-agent",
        relativePath: body.relativePath,
        expiresAtMs: Date.now() + 30000,
      });
    case "/workspaces/w/file": {
      const requested = url.searchParams.get("relativePath") ?? url.searchParams.get("path");
      if (["verify.py","verify.cjs"].includes(requested)) {
        const data = readFileSync(cwd+"/"+requested);
        return json({workspaceId:"w", relativePath:requested, content:data.toString(),etag:String(version),sizeBytes:data.length,modifiedAtMs:1});
      }
      if (req.method === "PUT") {
        assert.equal(body.lockToken, "lease");
        if (body.expectedEtag !== String(version)) {
          res.statusCode = 409;
          return json({ code: "etag_conflict", message: "stale file" });
        }
        assert.equal(body.relativePath, "demo.md");
        version++;
        writeFileSync(cwd + "/demo.md", body.content);
      }
      return json({
        workspaceId: "w",
        relativePath: "demo.md",
        content: readFileSync(cwd + "/demo.md", "utf8"),
        etag: String(version),
        sizeBytes: 6,
        modifiedAtMs: 1,
      });
    }
    case "/host/exec": {
      if (body.executable === "/usr/bin/python3") {
        assert.equal(body.runAsCallerUid, true);
        assert.deepEqual(body.arguments.slice(0,3),["-I","-S","-c"]);
        assert.ok(body.arguments[3].includes("--unshare-all"));
        assert.equal(body.workingDirectory, cwd);
        const result = spawnSync(body.executable, body.arguments, {cwd, encoding:"utf8",timeout:35000});
        return json({exitCode:result.status,stdout:result.stdout,stderr:result.stderr,timedOut:result.status===null});
      }
      assert.equal(body.executable, "git");
      assert.ok(workspaces.some((w) => w.rootPath === body.workingDirectory));
      assert.equal(body.runAsCallerUid, true);
      if (body.arguments.includes("core.fsmonitor=false")) {
        assert.match(req.headers["x-mistyberry-trace-id"], /^dispatch-(create|status)$/);
      }
      const result = spawnSync("git", body.arguments, {
        cwd: body.workingDirectory, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"],
      });
      if (result.error) throw result.error;
      return json({ exitCode: result.status, stdout: result.stdout, stderr: result.stderr });
    }
    case "/host/pty":
      assert.equal(body.runAsCallerUid, true);
      if (body.executable === "agy") {
        res.statusCode = 501;
        return json({ code: "unavailable", message: "use exec" });
      }
      return json({ sessionId: "p" });
    case "/host/pty/p/read":
      return json({
        data: '{"item":{"type":"agent_message","text":"cli"}}\r\n',
        nextOffset: 100,
        exited: true,
        exitCode: 0,
      });
    case "/tasks": {
      if (req.method === "GET") return json({ items: [...tasks.values()] });
      const row = { ...body, appId: "mistyberry-agent", cancelRequested: false, updatedAtMs: 1 };
      tasks.set(body.taskId, row);
      return json(row);
    }
    case "/notifications/send":
      return json({ messageId: "ok" });
    case "/preview/tickets":
      return json({
        port: body.port,
        ticket: "ok",
        previewOrigin: "http://test:83",
        bootstrapUrl: "http://test:83/start",
        expiresInSeconds: 60,
      });
    case "/secrets":
      return json({ items: [] });
    case "/audit":
    case "/host/pty/p":
    case "/host/pty/p/input":
    case "/host/pty/p/resize":
      return json({});
    default:
      if (path.startsWith("/workspaces/dsp_tree_") && req.method === "DELETE") {
        const id = path.slice("/workspaces/".length);
        const idx = workspaces.findIndex((w) => w.id === id);
        if (idx >= 0) workspaces.splice(idx, 1);
        return json({ deleted: true });
      }
      throw Error(path);
  }
});
const runs = [];
async function call(path, body, status = 200, account = "1", trace = true) {
  const row = await transport(path, body, status, account, trace);
  if (body && (path === "/sessions" || path.endsWith("/turns") || path.endsWith("/dispatch") || path === "/workbench/advanceGoal") &&
      row.engine === "custom" && row.status === "running") {
    runs.push(transport("/sessions/" + row.id + "/run", { turnKey: row.turnKey }));
  }
  return row;
}
function transport(path, body, status = 200, account = "1", trace = true) {
  return new Promise((ok, fail) => {
    const headers = account ? { "X-MistyBerry-Account-Id": account } : {};
    if ((path === "/photos/search" || path.startsWith("/receipts/")) && trace) headers["X-MistyBerry-Trace-Id"] = "photos-test";
    if (path.endsWith("/run") && trace) headers["X-MistyBerry-Trace-Id"] = "model-test";
    if (path.startsWith("/workbench/") && trace) headers["X-MistyBerry-Trace-Id"] = "workbench";
    if (path.startsWith("/verification/") && trace) headers["X-MistyBerry-Trace-Id"] = "page-test";
    if (path.startsWith("/checks/") && trace) headers["X-MistyBerry-Trace-Id"] = "check-test";
    if (path === "/tasks/workspace-check" && trace) headers["X-MistyBerry-Trace-Id"] = "workspace-check";
    if (path.startsWith("/libraries/")) headers["X-MistyBerry-Trace-Id"] = "library-test";
    if (body?.mode === "read-only-analysis") headers["X-MistyBerry-Trace-Id"] = "dispatch-create";
    if (path.startsWith("/dispatch/tasks/") && !body) headers["X-MistyBerry-Trace-Id"] = "dispatch-status";
    const out = request(
      { socketPath: app, method: body ? "POST" : "GET", path, headers },
      (res) => {
        let text = "";
        res.setEncoding("utf8");
        res.on("data", (data) => {
          text += data;
        });
        res.on("end", () => {
          if (res.statusCode !== status)
            return fail(Error(path + " " + res.statusCode + " " + text));
          ok(text.startsWith("{") || text.startsWith("[") ? JSON.parse(text) : text);
        });
        res.on("error", fail);
      },
    );
    out.on("error", fail);
    out.setTimeout(path.endsWith("/run") ? 45000 : 8000, () => out.destroy(Error("timeout: " + path)));
    out.end(body && JSON.stringify(body));
  });
}
const work = (name,...args) => call("/workbench/" + name,{args});
const rejectWork = (code,name,...args) => call("/workbench/" + name,{args},code);
async function waitApproval(id,kind) {
  for (let count=0; count<160; count++) {
    const {session} = await call("/sessions/"+id);
    if (session.pendingApproval?.kind === kind) return session.pendingApproval.approvalId;
    if (!["running","waiting-approval"].includes(session.status)) throw Error(JSON.stringify(session));
    await delay(25);
  }
  throw Error("Approval timed out: "+kind);
}
let child;
async function start(binary = executable, expected = JSON.parse(readFileSync(root + "/manifest.json", "utf8")).version, data = tmp) {
  child = spawn(binary, [], {
    cwd: tmp,
    env: {
      ...process.env,
      MISTYBERRY_APP_DATA_DIR: data,
      MISTYBERRY_APP_SOCKET: app,
      MISTYBERRY_KERNEL_SDK_SOCKET: sdk,
      MISTYBERRY_APP_INSTANCE_TOKEN: "test",
      Logging__LogLevel__Default: "Warning",
    },
    stdio: "inherit",
  });
  const until = Date.now()+15000;
  while (!existsSync(app)) {
    assert.equal(child.exitCode, null, "server exited before opening socket");
    assert.ok(Date.now() < until, "server did not open socket");
    await delay(25);
  }
  assert.equal((await call("/status")).version, expected);
}
async function stop() {
  if (child?.exitCode === null && child.kill()) await once(child, "exit");
}
try {
  mkdirSync(cwd);
  const git = (...args) => execFileSync("git", args, { cwd, stdio: ["ignore", "pipe", "pipe"] });
  git("init", "-q", "-b", "main");
  git("config", "user.name", "test");
  git("config", "user.email", "test@example.invalid");
  writeFileSync(cwd + "/demo.md", "before");
  git("add", "demo.md");
  git("commit", "-qm", "初始提交");
  server.listen(sdk);
  await once(server, "listening");
  if (process.env.MISTYBERRY_AGENT_BASELINE) {
    const data = tmp+"/migration";
    const baseline = process.env.MISTYBERRY_AGENT_BASELINE;
    await start(baseline,"1.12.0",data);
    const saved = await call("/sessions",{workspaceId:"w",title:"baseline",engine:"codex"});
    await stop();
    copyFileSync(data+"/agent.db",tmp+"/backup.db");
    await start(executable,undefined,data);
    const goal = await work("sessionGoal",saved.id,{action:"save",revision:0,objective:"migration",criterion:"visible",maxTurns:2,minutes:10});
    assert.equal(goal.status,"ready");
    await stop();
    await start(executable,undefined,data);
    assert.equal((await work("sessionGoal",saved.id,{action:"snapshot"})).objective,"migration");
    await stop();
    const restore = tmp+"/restore";
    mkdirSync(restore);
    copyFileSync(tmp+"/backup.db",restore+"/agent.db");
    await start(baseline,"1.12.0",restore);
    assert.equal((await call("/sessions/"+saved.id)).session.title,"baseline");
    await stop();
    actions.length=0;
    console.log("Native upgrade 1.12.0 to 1.13.0, restart, backup restore and rollback passed");
  }
  await start();
  assert.deepEqual(await call("/status", null, 401, ""), {
    code: "caller_required", message: "请从桌面打开",
  });
  const search = "/photos/search";
  await call(search, { query: "旅行" }, 401, "");
  await call(search, { query: "旅行" }, 401, "1", false);
  await call(search, { query: "旅行", provider: "other" }, 400);
  await call(search, { query: "a".repeat(121) }, 400);
  await call(search, { query: "  " }, 400);
  assert.deepEqual(actions, []);
  const requestId = "ab".repeat(16);
  const target = "/receipts/" + requestId;
  const query = { requestId, query: " 旅行 " };
  const reference = { reference: "a".repeat(32) };
  assert.deepEqual(await call(search, query), reference);
  assert.deepEqual(await call(search, { query: query.query, requestId: requestId.toUpperCase() }), reference);
  const receipt = await call(target);
  assert.equal(receipt.reference, reference.reference);
  assert.equal(receipt.status, "succeeded");
  assert.ok(receipt.expiresAtMs > Date.now());
  assert.doesNotMatch(JSON.stringify(receipt), /旅行|query|digest|test-signature/);
  await call(target, null, 404, "2");
  await call(target, null, 401, "1", false);
  await call(search, { requestId, query: "changed" }, 409);
  const denied = { query: "denied", requestId: "2".repeat(32) };
  const deniedReply = await call(search, denied, 403);
  assert.deepEqual(await call(search, denied, 403), deniedReply);
  assert.equal((await call("/receipts/" + "2".repeat(32))).reason, "denied");
  assert.deepEqual(actions, ["/tickets/issue", "/mcp/rpc", "/tickets/issue", "/mcp/rpc"]);
  const cancelId = "3".repeat(32);
  const cancelTarget = "/receipts/" + cancelId;
  const pending = call(search, { requestId: cancelId, query: "cancel" }, 409);
  for (let i = 0; i < 100 && actions.length < 6; i++) await delay(5);
  await call(search, { requestId: cancelId, query: "cancel" }, 409);
  assert.equal((await call(cancelTarget + "/cancel", {})).status, "cancelled");
  await pending;
  assert.equal((await call(cancelTarget)).status, "cancelled");
  assert.equal(actions.length, 6);
  assert.deepEqual(await call(target + "/cancel", {}), receipt);
  const expired = { requestId: expiredId, query: "旅行" };
  await call(search, expired, 409);
  const expiredReceipt = await call("/receipts/" + expiredId);
  assert.ok(expiredReceipt.expiresAtMs <= Date.now());
  assert.ok(!("reference" in expiredReceipt));
  await call(search, expired, 409);
  assert.equal(actions.length, 8);
  const invalid = { requestId: "7".repeat(32), query: "  " };
  await call(search, invalid, 400);
  await call(search, invalid, 400);
  assert.equal((await call("/receipts/" + invalid.requestId)).reason, "invalid_request");
  assert.equal(actions.length, 8);
  const engines = (await call("/engines")).engines;
  assert.deepEqual(engines.map((e) => e.runtime.id), ["codex", "agy", "opencode", "deepseek-harness", "cursor", "api"]);
  assert.ok(engines[0].runtime.features.includes("steer"));
  assert.ok(engines[1].runtime.features.includes("availableCommands"));
  const beforeCatalog = actions.length;
  const models = await call("/engines?engine=custom");
  assert.equal(models.models[0].id, "model");
  assert.match(models.models[0].name, /test.*up/);
  assert.equal(models.runtime.skills, null);
  assert.equal(models.runtime.mcp, null);
  assert.equal(models.runtime.protocol, "openai-compatible");
  assert.deepEqual(actions.slice(beforeCatalog).filter((a) => a.startsWith("/ai/") || a.includes("secrets")), ["/ai/models"]);
  await call("/projects", { ...workspace, defaultEngine: "custom" }, 400);
  const createdProject = await call("/projects", { ...workspace, defaultEngine: "custom", defaultApiMode: "direct" });
  assert.equal(createdProject.id, "w");
  assert.equal((await call("/projects"))[0].defaultApiMode, "direct");
  assert.equal((await call("/projects"))[0].rootPath, cwd);
  assert.equal((await call("/workspaces?projectId=w"))[0].worktreePath, cwd);
  const ws = { workspaceId: "w" };
  const post = (path, body = {}) => call(path, { ...ws, ...body });
  assert.equal((await post("/git/status")).isClean, true);
  assert.equal((await post("/git/branches")).current, "main");
  assert.equal((await post("/git/worktrees")).items.length, 1);
  assert.equal((await post("/editor/tree")).items[0].name, "demo.md");
  const locate = { requestId: "4".repeat(32), relativePath: "demo.md" };
  const located = await post("/receipts/locate", locate);
  assert.equal(located.summary, "file");
  assert.doesNotMatch(JSON.stringify(located), /demo.md|workspace|digest|relativePath/);
  const locatePath = "/receipts/" + locate.requestId;
  assert.deepEqual(await call(locatePath), located);
  await call("/receipts/locate", { ...ws, ...locate }, 404, "2");
  await call("/receipts/locate", { ...ws, ...locate }, 404, "2");
  assert.equal((await call(locatePath, null, 200, "2")).reason, "not_found");
  const beforeRevoke = actions.filter((x) => x === "/workspaces/w/tree").length;
  revokeAfterTree = true;
  const revoked = { ...ws, ...locate, requestId: "8".repeat(32) };
  await call("/receipts/locate", revoked, 403);
  const rejected = await call("/receipts/" + revoked.requestId);
  assert.equal(rejected.status, "failed");
  assert.equal(rejected.reason, "denied");
  assert.ok(!("summary" in rejected));
  assert.ok(!("summary" in (await call(locatePath))));
  assert.ok(!("summary" in (await call(locatePath + "/cancel", {}))));
  await call("/receipts/locate", { ...ws, ...locate }, 403);
  workspaces.unshift(workspace);
  await call("/receipts/locate", revoked, 403);
  assert.ok(!("summary" in (await call(locatePath))));
  assert.equal(actions.filter((x) => x === "/workspaces/w/tree").length, beforeRevoke + 1);
  await call(
    "/editor/writeFile",
    { ...ws, relativePath: "demo.md", content: "stale", expectedEtag: "0" },
    409,
  );
  assert.equal(actions.at(-1), "release");
  const [cp] = await post("/checkpoints/create", { paths: ["demo.md"], label: "before" });
  const input = {
    engine: "custom",
    apiMode: "assistant",
    initialPrompt: "edit",
    clientRequestId: "create",
    model: "model",
    workspaceTools: true,
    mode: "accept-edits",
  };
  const { id } = await post("/sessions", input);
  const path = "/sessions/" + id;
  assert.equal((await post("/sessions", input)).id, id);
  const editId = await waitApproval(id,"workspace-edit");
  assert.equal(readFileSync(cwd+"/demo.md","utf8"),"before");
  await call("/workbench/previewEdit",{args:[id,editId]},401,"1",false);
  await call("/workbench/previewEdit",{args:[id,editId]},404,"2");
  const edit = await work("previewEdit",id,editId);
  assert.equal(edit.before,"before");
  assert.equal(edit.after,"edited");
  await rejectWork(409,"approveAction",id,editId,true,null,"stale");
  await work("approveAction",id,editId,true,null,edit.revision);
  await rejectWork(404,"approveAction",id,editId,true,null,edit.revision);
  const events = await call(path + "/stream?afterSeq=1");
  assert.match(events, /hello/);
  assert.match(events, /event: done/);
  assert.equal((await call(path)).session.status, "completed");
  const statusInput = { requestId: "5".repeat(32), sessionId: id };
  const status = await post("/receipts/status", statusInput);
  assert.equal(status.summary, "completed");
  assert.doesNotMatch(JSON.stringify(status), /workspace|sessionId|digest/);
  workspace.createdAtMs++;
  await call("/receipts/status", { ...ws, ...statusInput }, 403);
  assert.ok(!("summary" in (await call("/receipts/" + status.id))));
  workspace.createdAtMs--;
  await call(path, null, 404, "2");
  assert.equal((await call(path + "/events?afterSeq=1")).events[0].sequence, 2);
  assert.ok(actions.indexOf("release") > actions.indexOf("acquire"));
  assert.equal((await post("/editor/readFile", { relativePath: "demo.md" })).content, "edited");
  assert.match((await post("/git/diff")).diff, /edited/);
  assert.equal((await post("/git/stage", { paths: ["demo.md"] })).files[0].staged, true);
  const view = await post("/checkpoints/preview", { id: cp.id });
  await post("/checkpoints/restore", { id: cp.id, revision: view.revision, scope: "both" });
  assert.equal((await post("/git/status")).isClean, true);
  await post("/editor/writeFile", {
    relativePath: "demo.md",
    content: "updated",
    expectedEtag: String(version),
  });
  assert.ok((await post("/git/commit", { message: "提交更改", stageAll: true })).commitSha);
  const { latestSequence, events: history } = await call(path);
  const first = history.find((e) => e.kind === "assistant").sequence;
  const review = await post("/reviews/create", {
    source: { sessionId: id, startSequence: first, endSequence: first + 1, ordinal: 1 },
    excerpt: "hello world",
    comment: "note",
    recipientAccountId: "2",
    minutes: 15,
    first: 1,
    last: 1,
    requestId: "rev",
  });
  assert.equal(
    (await post("/reviews/thread", { reviewId: review.reviewId, action: "resolve", revision: 1 }))
      .resolved,
    true,
  );
  const invited = { reviewId: review.reviewId, direction: "received", action: "open", revision: 2 };
  assert.equal((await call("/reviews/thread", invited, 200, "2")).excerpt, "hello world");
  await call("/reviews/thread", invited, 404, "3");
  await post("/reviews/thread", { reviewId: review.reviewId, action: "revoke", revision: 2 });
  await call("/reviews/thread", invited, 404, "2");
  assert.equal(chats[0].systemPrompt, models.assistantPolicy.systemPrompt);
  assert.match(chats[0].systemPrompt, /coding assistant/);
  assert.deepEqual(chats[0].tools.map((t) => t.name), ["read_file", "list_files", "apply_patch"]);
  const turn = { clientRequestId: "next", prompt: "more", apiMode: "assistant" };
  const queue = await call(path + "/queue", { action: "enqueue", revision: 0, turn });
  await call(path + "/queue", { action: "pause", revision: 0 }, 409);
  await call(path + "/dispatch", {
    clientRequestId: "next",
    queueRevision: queue.revision,
    expectedSequence: latestSequence,
  });
  await call(path + "/stream");
  assert.equal((await call(path + "/queue", { action: "snapshot" })).items.length, 0);
  assert.deepEqual(chats.at(-1).messages.map((m) => [m.role, m.content]), [
    ["user", "edit"], ["assistant", "hello world"], ["user", "more"],
  ]);
  assert.equal(chats.at(-1).tools ?? null, null);
  await call(path + "/turns", { prompt: "wait", mode: "plan", apiMode: "assistant" });
  await delay(100);
  await call(path + "/interrupt", {});
  await call(path + "/stream");
  assert.equal((await call(path)).session.status, "interrupted");
  await call(path + "/turns", { prompt: "resume", apiMode: "assistant" });
  await call(path + "/stream");
  assert.deepEqual(chats.at(-1).messages.map((m) => m.content),
    ["edit", "hello world", "more", "hello world", "resume"]);
  await call(path + "/turns", { prompt: "fresh", apiMode: "assistant", skipHistory:true });
  await call(path + "/stream");
  assert.deepEqual(chats.at(-1).messages.map(m=>m.content),["fresh"]);
  assert.equal(chats.at(-1).systemPrompt,models.assistantPolicy.systemPrompt);
  await call(path + "/turns", { prompt: "x".repeat(63999), apiMode: "assistant" });
  await call(path + "/stream");
  assert.equal(chats.at(-1).messages.length, 1);
  await call(path + "/turns", { prompt: "wait", apiMode: "assistant" });
  await delay(100);
  await call(path + "/interrupt", {});
  await call(path + "/stream");
  const raw = { engine: "custom", model: "model", apiMode: "direct", native: true, mode: "plan" };
  {
  await call("/sessions",{...ws,...raw,initialPrompt:"no browser",browserPreview:true},400);
  const checkSession=await call("/sessions",{...ws,engine:"custom",model:"model",initialPrompt:"check the app",browserPreview:true,apiMode:"assistant",mode:"plan"});
  const path="/sessions/"+checkSession.id;
  await call(path+"/stream");
  assert.match(chats.at(-1).messages.at(-1).content,/mistyberry-browser/);
  assert.doesNotMatch(JSON.stringify((await call(path)).events),/Propose a MistyBerry Browser/);
  const access={workspaceId:"w"};
  const inspect={...access,plan:{port:5173,path:"/local-only",screenshot:true,steps:[{kind:"expect",target:"#status",value:"private-value"}]}};
  const verify=(what,data,status=200,who="1",trace=true)=>call("/verification/"+what,data,status,who,trace);
  await verify("review",inspect,401,"1",false);
  await verify("review",{...inspect,workspaceId:"missing"},404);
  await verify("run", {...inspect,runId:"invented"},409);
  await verify("review",{...inspect,plan:{...inspect.plan,port:"5173"}},400);
  await verify("review",{...inspect,plan:{...inspect.plan,path:123}},400);
  const grant=await verify("review",inspect);
  const input={...inspect,runId:grant.runId};
  assert.equal((await verify("run",input)).after,"only-ephemeral");
  assert.deepEqual(await verify("history",access,200,"2"),[]);
  const log=await verify("history",access);
  assert.equal(log.length,1);
  assert.equal(log[0].results[0].kind,"expect");
  assert.doesNotMatch(JSON.stringify(log),/private-value|local-only|#status|only-ephemeral|not-stored/);
  const slow={...inspect,plan:{...inspect.plan,path:"/slow"}};
  const approved=await verify("review",slow);
  const cancel={...access,runId:approved.runId};
  const waiting=verify("run",{...slow,...cancel});
  await delay(120);
  assert.equal((await verify("cancel",cancel,200,"2")).cancelled,false);
  assert.equal((await verify("cancel",cancel)).cancelled,true);
  assert.equal((await waiting).code,"cancelled");
  assert.equal((await verify("history",access)).length,1);
  await verify("clear",access);
  assert.deepEqual(await verify("history",access),[]);
  }
  const firstText = "  only my message\n  ";
  const directStart = actions.length;
  const startCount = chats.length;
  await call("/sessions", { ...ws, ...raw, apiMode: undefined, initialPrompt: "missing" }, 400);
  await call("/sessions", { ...ws, ...raw, engine: "agy", initialPrompt: "bad" }, 400);
  await call(path + "/turns", { ...raw, prompt: "change" }, 400);
  const direct = await transport("/sessions", { ...ws, ...raw, initialPrompt: firstText });
  const directPath = "/sessions/" + direct.id;
  const launch = { turnKey: direct.turnKey };
  await transport(directPath + "/run", launch, 401, "1", false);
  await transport(directPath + "/run", launch, 404, "2");
  await transport(directPath + "/run", {turnKey:"wrong"}, 409);
  assert.equal(chats.length, startCount);
  await Promise.all([call(directPath + "/run", launch), call(directPath + "/run", launch)]);
  assert.equal(chats.length, startCount + 1);
  await call(directPath + "/stream");
  const snapshot = await call(directPath);
  assert.equal(snapshot.session.apiMode, "direct");
  assert.equal(snapshot.events[0].content, firstText);
  const checkDirect = (text) => {
    const body = chats.at(-1);
    assert.equal(body.modelLogicalName, "model");
    assert.ok(!body.systemPrompt && !body.prompt && !body.tools);
    assert.deepEqual(body.messages.map((m) => [m.role, m.content]), [["user", text]]);
  };
  checkDirect(firstText);
  for (const invalid of [{ skipHistory:true }, { workspaceTools: true }, { mode: "accept-edits" }, { systemPrompt: "inject" },
    { apiMode: "assistant" }, { apiMode: undefined }, { model: null }, { model: "other" }, { segment: "hidden" }, { effort: "high" }]) {
    await call(directPath + "/turns", { ...raw, prompt: "bad", ...invalid }, 400);
  }
  const queued = { apiMode: "direct", prompt: "  /compact\n", clientRequestId: "direct-queue" };
  await call(directPath + "/queue", { action: "enqueue", revision: 0, turn: { ...queued, workspaceTools: true } }, 400);
  const directQueue = await call(directPath + "/queue", { action: "enqueue", revision: 0, turn: queued });
  await call(directPath + "/dispatch", {
    clientRequestId: queued.clientRequestId,
    queueRevision: directQueue.revision,
    expectedSequence: snapshot.latestSequence,
  });
  await call(directPath + "/stream");
  checkDirect(queued.prompt);
  await call(directPath + "/turns", { apiMode: "direct", prompt: "unexpected tool" });
  await call(directPath + "/stream");
  assert.equal((await call(directPath)).session.status, "failed");
  await Promise.all(runs);
  const abandoned = await transport("/sessions", { ...ws, ...raw, initialPrompt: "abandoned" });
  await call("/sessions/" + abandoned.id + "/interrupt", {});
  const abortedModel = await call("/sessions/" + abandoned.id + "/run", { turnKey: abandoned.turnKey });
  assert.equal(abortedModel.status, "interrupted");
  assert.equal(chats.length, startCount + 3);
  assert.ok(!actions.slice(directStart).some((a) => a.includes("cli") || a.includes("read-file")));
  for (const engine of ["agy", "codex", "opencode", "deepseek-harness", "cursor"]) {
    const cli = await post("/sessions", { engine, initialPrompt: "hello" });
    assert.match(await call("/sessions/" + cli.id + "/stream"), new RegExp(`cli:${engine}:${engine}-ext-1`));
    const snap = await call("/sessions/" + cli.id);
    assert.equal(snap.session.externalSessionId, engine + "-ext-1");
    await call("/sessions/" + cli.id + "/turns", { prompt: "follow up" });
    assert.match(await call("/sessions/" + cli.id + "/stream"), new RegExp(`cli:${engine}:${engine}-ext-1`));
  }
  const upload = async (relativePath, bytes) => {
    const sha256 = createHash("sha256").update(bytes).digest("hex").toUpperCase();
    const row = await work("beginAttachment", "w", {relativePath, size: bytes.length, sha256});
    const id = row.attachmentId;
    for (let offset = 0; offset < bytes.length; offset += row.partSize) {
      const content = bytes.subarray(offset, offset + row.partSize).toString("base64");
      await work("uploadAttachmentPart", "w", id, offset / row.partSize, content);
      await work("uploadAttachmentPart", "w", id, offset / row.partSize, content);
    }
    assert.equal((await work("completeAttachment", "w", id)).ready, true);
    assert.equal((await work("beginAttachment", "w", {relativePath, size: bytes.length, sha256})).attachmentId, id);
    return id;
  };
  const binary = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/aVYAAAAASUVORK5CYII=", "base64");
  const photo = await upload("demo.png", binary);
  const photoPreview = await work("previewAttachment", "w", {attachmentId: photo, kind:"image"});
  assert.equal(photoPreview.mimeType, "image/png");
  const download = await work("downloadAttachmentPart", "w", photo, 0);
  assert.equal(download.content, binary.toString("base64"));
  await call("/workbench/downloadAttachmentPart",{args:["w",photo,0]},404,"2");
  const note = await upload("folder/demo.txt", Buffer.from("first\nexact text\n" + "x".repeat(262144)));
  const excerpt = await work("previewAttachment","w",{attachmentId:note,kind:"text",startLine:2,endLine:2});
  assert.equal(excerpt.content,"exact text");
  await call("/workbench/previewAttachment",{args:["w",{attachmentId:note,kind:"image"}]},400);
  const fixture = (files) => execFileSync("python3", ["-c", [
    "import io, json, sys, zipfile",
    "f = io.BytesIO()",
    "with zipfile.ZipFile(f, 'w') as z:",
    "    for name, data in json.loads(sys.argv[1]).items(): z.writestr(name, data)",
    "sys.stdout.buffer.write(f.getvalue())",
  ].join("\n"), JSON.stringify(files)]);
  const pdfFile = () => {
    const text = "BT /F1 12 Tf 20 50 Td (MistyBerry PDF) Tj ET";
    const objects = [
      "<< /Type /Catalog /Pages 2 0 R >>",
      "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
      "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
      "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
      "<< /Length "+text.length+" >>\nstream\n"+text+"\nendstream",
    ];
    let pdf="%PDF-1.4\n", table="xref\n0 6\n0000000000 65535 f \n";
    for(const [i,value] of objects.entries()){
      table+=String(pdf.length).padStart(10,"0")+" 00000 n \n";
      pdf+=(i+1)+" 0 obj\n"+value+"\nendobj\n";
    }
    return Buffer.from(pdf+table+"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n"+pdf.length+"\n%%EOF\n");
  };
  const pdf = await upload("sample.pdf", pdfFile());
  assert.equal((await work("inspectAttachment","w",pdf)).count,1);
  assert.match((await work("previewAttachment","w",{attachmentId:pdf,kind:"pdf",startLine:1,endLine:1})).content,/MistyBerry PDF/);
  const word = await upload("demo.docx",fixture({"word/document.xml":"<doc><p><t>one</t></p><p><t>two</t></p></doc>"}));
  assert.equal((await work("inspectAttachment","w",word)).count,2);
  assert.equal((await work("previewAttachment","w",{attachmentId:word,kind:"word",startLine:2,endLine:2})).content,"two");
  const book = await upload("book.xlsx",fixture({
    "xl/_rels/workbook.xml.rels":'<rels><Relationship Id="r1" Target="worksheets/sheet1.xml"/></rels>',
    "xl/workbook.xml":'<workbook><sheet id="r1" name="demo"/></workbook>',
    "xl/worksheets/sheet1.xml":'<worksheet><row><c r="A1"><v>7</v></c></row><row hidden="1"><c r="A2"><v>hidden</v></c></row></worksheet>'
  }));
  assert.equal((await work("previewAttachment","w",{attachmentId:book,kind:"sheet",section:"demo",cells:"A1:A2"})).content,"A1\t7");
  const zip = await upload("files.zip",fixture({"example.txt":"first\nsecond"}));
  assert.equal((await work("previewAttachment","w",{attachmentId:zip,kind:"archive",section:"example.txt",startLine:1,endLine:1})).content,"first");
  const unsafe = await upload("bad.zip",fixture({"../outside":"no"}));
  await call("/workbench/inspectAttachment",{args:["w",unsafe]},400);
  const sourceTarget = {kind:"file",path:"demo.md",startLine:1,endLine:1};
  const quote = await work("previewQuote","w",{sessionId:id,startSequence:first,endSequence:first+1,offset:1,length:4});
  assert.equal(quote.content,"ello");
  const staleSource = await work("previewSource","w",sourceTarget);
  version++;
  const code = await work("previewSource","w",sourceTarget);
  const multimodal = { ...ws, model:"model", apiMode:"assistant", engine:"custom", initialPrompt:"explain",
    attachments:[photoPreview.reference,excerpt.reference], quotes:[quote.reference], references:[code.reference] };
  await call("/sessions",{...multimodal,references:[staleSource.reference]},409);
  await call("/sessions",{...multimodal,apiMode:"direct"},400);
  await call("/sessions",{...multimodal,model:"unknown"},409);
  const attached = await call("/sessions",multimodal);
  const attachedPath = "/sessions/"+attached.id;
  await call(attachedPath+"/stream");
  const attachedEvents = (await call(attachedPath)).events;
  assert.equal(attachedEvents[0].content,"explain");
  assert.equal(attachedEvents[0].payload.attachments[0].relativePath,"demo.png");
  assert.ok(!JSON.stringify(attachedEvents).includes(binary.toString("base64")));
  assert.ok(attachedEvents.every(row=>row.metadata.schema==="mistyberry.turn.v1" && row.metadata.turnId==="1"));
  assert.equal(attachedEvents.filter(row=>row.metadata.terminal).length,1);
  assert.equal(attachedEvents.at(-1).metadata.status,"completed");
  assert.ok(attachedEvents.some(row=>row.metadata.type==="usage"));
  const delivered = chats.at(-1).messages.at(-1);
  assert.equal(delivered.images[0].data,binary.toString("base64"));
  for (const value of ["exact text","demo.md","ello"]) assert.ok(delivered.content.includes(value));
  const savedTurn = { apiMode:"assistant",clientRequestId:"stale",prompt:"repeat",references:[code.reference] };
  const pendingContext = await call(attachedPath+"/queue",{action:"enqueue", revision:0,turn:savedTurn});
  version++;
  await call(attachedPath+"/dispatch",{clientRequestId:"stale",queueRevision:pendingContext.revision,
    expectedSequence:attachedEvents.at(-1).sequence},409);
  assert.equal((await call(attachedPath+"/queue",{action:"snapshot"})).items.length,1);
  await call(attachedPath+"/queue",{action:"cancel",revision:pendingContext.revision,clientRequestId:"stale"});
  await work("cancelAttachment","w",photo);
  await call("/workbench/downloadAttachmentPart",{args:["w",photo,0]},404);
  await call(attachedPath+"/organize",{revision:0, field:"title",value:"Saved context"});
  await call(attachedPath+"/organize",{revision:0, field:"title",value:"stale"},409);
  await call(attachedPath+"/organize",{revision:1, field:"archived",value:true});
  await call(attachedPath+"/turns",{apiMode:"assistant",prompt:"blocked"},409);
  await call(attachedPath+"/organize",{revision:2, field:"archived",value:false});
  assert.equal((await call(attachedPath)).session.title,"Saved context");
  for (const prompt of ["partial", "upstream error"]) {
    await call(attachedPath+"/turns",{apiMode:"assistant",prompt});
    await call(attachedPath+"/stream");
    const failedTurn = await call(attachedPath);
    assert.equal(failedTurn.session.status,"failed");
    assert.equal(failedTurn.events.at(-1).metadata.status,"failed");
  }
  const project = (await call("/projects"))[0];
  const pinned = await work("pinProject","w",project.version,true);
  assert.equal(pinned.pinned,true);
  await call("/workbench/pinProject",{args:["w",project.version,false]},409);
  assert.equal((await call("/projects"))[0].pinned,true);
  const [tool] = await work("mcpTools","w");
  assert.equal(tool.name, "docs/lookup");
  const {items:[native]} = await work("nativeHistory","w","codex");
  const preview = await work("previewHistory","w","codex", native);
  const source = {...native,revision:preview.revision,action:"import",clientRequestId:"import1"};
  await work("archiveHistory","w",{...source,archived:true});
  assert.equal((await work("archivedHistory","w")).items[0].externalId,native.externalId);
  await work("archiveHistory","w",{...source,archived:false});
  const imported = await work("connectHistory","w","codex",source);
  assert.equal((await work("connectHistory","w","codex",source)).id,imported.id);
  assert.equal((await call("/sessions/"+imported.id)).events[0].content,"Original prompt");
  const fork = await work("connectHistory","w","codex",{...source,action:"fork",clientRequestId:"fork1",throughTurnId:"first"});
  assert.equal(fork.externalSessionId,"fork-id");
  assert.notEqual(fork.id,imported.id);
  const live = await post("/sessions",{engine:"codex",initialPrompt:"live coding",mode:"accept-edits",mcpTool:tool});
  const waitFor = async (matches) => {
    for (let i=0;i<100;i++) {
      const snapshot = await call("/sessions/"+live.id);
      if (matches(snapshot)) return snapshot;
      await delay(20);
    }
    throw Error("Interaction timeout");
  };
  const ready = await waitFor(s=>s.events.some(e=>e.payload?.type==="turnDiff"));
  const steer = [live.id,ready.events[0].payload.turnId,"request1","More details"];
  await call("/workbench/steerTurn",{args:steer},404,"2");
  await work("steerTurn",...steer);
  await work("steerTurn",...steer);
  await waitFor(s=>s.pendingApproval?.approvalId==="a1" && s.status==="waiting-approval");
  await work("approveAction",live.id,"a1",true);
  await waitFor(s=>s.events.some(e=>e.payload?.type==="dev.input.requested"));
  await work("answerInput",live.id,"f".repeat(32),[["private answer"]]);
  await call("/sessions/"+live.id+"/interrupt",{});
  const finished = await waitFor(s=>s.status==="interrupted");
  assert.doesNotMatch(JSON.stringify(finished),/private answer/);
  assert.deepEqual(controls,["steer","approve","answer","interrupt"]);
  const hits = await work("searchMessages","w","More details");
  assert.equal(hits.items[0].sessionId,live.id);
  const pty = await post("/pty/open");
  await call("/pty/read", pty, 404, "2");
  for (const action of ["read", "input", "resize", "close"]) await post("/pty/" + action, pty);
  assert.equal((await post("/preview", { port: 3000 })).ticket, "ok");
  for (const route of ["/tasks", "/audit", "/notifications/send"])
    assert.ok(actions.includes(route));
  await call("/tasks/workspace-check", {}, 401, "1", false);
  await call("/tasks/workspace-check", { taskId: "forged" }, 400);
  const probe = await call("/tasks/workspace-check", {});
  assert.equal(probe.status, "completed");
  assert.match(probe.taskId, /^mistyberry-agent:workspace-check-[0-9a-f]{32}$/);
  assert.deepEqual(Object.keys(probe).sort(), ["status", "taskId", "updatedAtMs"]);
  for (const [name, input] of [
    ["files.search", { grantToken: "b".repeat(64), query: "sample" }],
    ["files.stat", { reference: "b".repeat(32) }],
    ["files.locate", { reference: "b".repeat(32) }],
    ["tasks.get", { taskId: probe.taskId }],
  ]) {
    assert.deepEqual(await call("/checks/" + name, input), { name });
  }
  await call("/checks/tasks.cancel", {}, 404);
  await call("/checks/files.stat", {}, 401, "1", false);
  // Crash only the isolated fixture after ticket issue and before the RPC response.
  const restart = { requestId: "9".repeat(32), query: "restart" };
  const restartPath = "/receipts/" + restart.requestId;
  const lost = assert.rejects(call(search, restart), /socket hang up|ECONNRESET|aborted/);
  await Promise.race([interrupted, delay(4000, null, { ref: false })]);
  assert.equal((await call(restartPath)).status, "running");
  const orphan = await transport(attachedPath+"/turns",{apiMode:"assistant",prompt:"awaiting claim"});
  assert.equal(orphan.status,"running");
  const exited = once(child, "exit");
  assert.ok(child.kill("SIGKILL"));
  await exited;
  await lost;
  rmSync(app, { force: true });
  const ticketCount = actions.filter((x) => x === "/tickets/issue").length;
  await start();
  const recovered = await call(restartPath);
  assert.equal(recovered.status, "failed");
  assert.equal(recovered.reason, "server_restarted");
  assert.match(recovered.finishedAt, /T.*Z$/);
  assert.doesNotMatch(JSON.stringify(recovered), /digest|test-signature|reference/);
  await call(search, restart, 409);
  await call(search, denied, 403);
  await call(search, expired, 409);
  assert.ok(!("reference" in (await call("/receipts/" + expiredId))));
  assert.ok(!("summary" in (await call(locatePath))));
  await stop();
  await start();
  assert.deepEqual(await call(restartPath), recovered);
  assert.equal((await call(directPath)).session.apiMode, "direct");
  const reopened = await call(attachedPath);
  assert.equal(reopened.session.title,"Saved context");
  assert.equal(reopened.session.status,"interrupted");
  assert.equal(reopened.events.at(-1).metadata.status,"interrupted");
  assert.equal(reopened.events.filter(event => event.metadata.turnId===orphan.turnKey && event.metadata.terminal).length,1);
  assert.equal(reopened.events[0].payload.attachments[0].relativePath,"demo.png");
  assert.deepEqual(await call(target), receipt);
  assert.deepEqual(await call(search, query), reference);
  assert.equal(actions.filter((x) => x === "/tickets/issue").length, ticketCount);
  assert.equal((await call(cancelTarget)).status, "cancelled");
  assert.equal((await call(path)).session.status, "interrupted");
  assert.deepEqual(await call("/libraries/development/roots"), [{ id: "w", root: cwd }]);
  assert.deepEqual(await call("/libraries/work/roots"), []);
  const tree = await call("/workspaces", { projectId: "w", branchName: "library-test", baseRef: "main" });
  assert.ok(existsSync(tree.worktreePath + "/demo.md"));
  assert.deepEqual(await call("/libraries/work/roots"), [{ id: "tree", root: tree.worktreePath }]);
  assert.deepEqual(await call("/libraries/development/roots", null, 200, "2"), []);
  assert.deepEqual(await call("/libraries/work/roots", null, 200, "2"), []);
  await verifyHarness({work, rejectWork, call, post, waitApproval, tree, cwd, git, chats, models, runs, directPath});
  const opId = "c".repeat(32);
  const createdDispatch = await call("/dispatch/tasks", {
    workspaceId: "w",
    mode: "isolated-worktree",
    prompt: "inspect repo",
    operationId: opId,
    callerAppId: "mistyberry-mind",
  }, 201);
  assert.equal(createdDispatch.mode, "isolated-worktree");
  assert.equal(createdDispatch.replayed, false);
  const replayedDispatch = await call("/dispatch/tasks", {
    workspaceId: "w",
    mode: "isolated-worktree",
    prompt: "inspect repo",
    operationId: opId,
    callerAppId: "mistyberry-mind",
  }, 200);
  assert.equal(replayedDispatch.taskId, createdDispatch.taskId);
  assert.equal(replayedDispatch.replayed, true);
  let settledDispatch = createdDispatch;
  for (let i = 0; i < 60 && (settledDispatch.status === "queued" || settledDispatch.status === "running"); i++) {
    await delay(100);
    settledDispatch = await call("/dispatch/tasks/" + createdDispatch.taskId);
  }
  assert.equal(settledDispatch.status, "completed");
  assert.ok(settledDispatch.baseCommit && settledDispatch.baseCommit.length >= 7);
  assert.ok(settledDispatch.worktreeBranch && settledDispatch.worktreeBranch.startsWith("mistyberry-dispatch/"));
  assert.ok(settledDispatch.changedFilesCount >= 1);
  assert.equal(existsSync(cwd + "/dispatch-note.md"), false);
  const rework = await call("/dispatch/tasks/" + createdDispatch.taskId + "/rework");
  assert.equal(rework.reworkReady, true);
  assert.equal(rework.hasUncommittedChanges, true);
  assert.equal(rework.baseCommit, settledDispatch.baseCommit);
  const cancelOpId = "e".repeat(32);
  const cancelledAfterDone = await call("/dispatch/tasks/" + createdDispatch.taskId + "/cancel", {
    operationId: "d".repeat(32),
  }, 200);
  assert.equal(cancelledAfterDone.status, "completed");
  let createdBeforeHeaders = false;
  const readOnly = call("/dispatch/tasks", {
    workspaceId: "w",
    mode: "read-only-analysis",
    prompt: "read only check",
    operationId: cancelOpId,
    callerAppId: "mistyberry-mind",
  }, 201);
  readOnly.then(() => { createdBeforeHeaders = true; });
  await Promise.race([handshake.promise, delay(1500).then(() => assert.fail("missing CLI handshake"))]);
  await delay(50);
  assert.equal(createdBeforeHeaders, false);
  sendHeaders.resolve();
  const roDispatch = await readOnly;
  assert.equal(roDispatch.status, "running");
  assert.equal((await call("/dispatch/tasks/" + roDispatch.taskId)).status, "running");
  sendReply.resolve();
  let settledRo = roDispatch;
  for (let i = 0; i < 60 && (settledRo.status === "queued" || settledRo.status === "running"); i++) {
    await delay(100);
    settledRo = await call("/dispatch/tasks/" + roDispatch.taskId);
  }
  assert.equal(settledRo.status, "completed");
  assert.equal(settledRo.mode, "read-only-analysis");
  assert.match(settledRo.summary, /cli:codex/);
  assert.equal(settledRo.changedFilesCount, 0);
  const deniedInput = { workspaceId: "w", mode: "read-only-analysis", prompt: "budget denied", operationId: "1".repeat(32) };
  const deniedTask = await call("/dispatch/tasks", deniedInput, 201);
  assert.equal(deniedTask.status, "failed");
  assert.doesNotMatch(JSON.stringify(deniedTask), /private-budget-error/);
  assert.equal((await call("/dispatch/tasks", deniedInput)).taskId, deniedTask.taskId);
  const altered = await call("/dispatch/tasks", { ...deniedInput, operationId: "2".repeat(32), prompt: "workspace change" }, 201);
  assert.equal(altered.status, "running");
  let changedTask = altered;
  for (let i = 0; i < 30 && changedTask.status === "running"; i++) {
    await delay(30);
    changedTask = await call("/dispatch/tasks/" + altered.taskId);
  }
  assert.equal(changedTask.status, "failed");
  assert.doesNotMatch(JSON.stringify(changedTask), /cli:codex|unplanned.md/);
  assert.equal(readOnlyRequests, 3);
  console.log(
    "Native UDS smoke passed: multimodal context, code ranges, quotes, PNG, ZIP, XLSX, DOCX, PDF, event lifecycle, Photos search, libraries, projects, direct and assistant model turns, Git, files, checkpoints, lock, reviews, stream, queue, interrupt, CLI, PTY, preview, page checks, dispatch, reporting and restart",
  );
} catch (error) {
  console.error(error);
  throw error;
} finally {
  await stop();
  server.close();
  rmSync(tmp, { recursive: true, force: true });
}
