// 仅由 ai-acp-engines.sh 在临时 HOME 和断网命名空间中执行。
import assert from "node:assert/strict";
import { execFileSync, spawn } from "node:child_process";
import { createHmac, randomBytes } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { networkInterfaces } from "node:os";
import { createConnection, createServer as listen } from "node:net";
import { createInterface } from "node:readline";
import { once } from "node:events";
import { setTimeout as pause } from "node:timers/promises";

assert.equal(process.env.HOME, "/home/demo");
assert.deepEqual(Object.keys(networkInterfaces()), ["lo"]);
const cwd = process.cwd();
const home = process.env.HOME;
const cli = (name, ...args) =>
  execFileSync(name, args, { encoding: "utf8", timeout: 20000 }).trim();
for (const binary of ["opencode", "dsh", "cursor-agent"])
  console.log(binary, cli(binary, "--version"));
const model = "mistyberry-test";
const requests = [];
const provider = createServer(async (req, res) => {
  let body = "";
  for await (const chunk of req) body += chunk;
  const input = JSON.parse(body);
  assert.equal(input.model, model);
  requests.push(input.messages);
  const meta = { id: "chatcmpl-test", created: 1750000000, model };
  const usage = { prompt_tokens: 31, completion_tokens: 4, total_tokens: 35 };
  const message = { role: "assistant", content: "MistyBerry OK" };
  if (!input.stream) {
    res.writeHead(200, { "Content-Type": "application/json" });
    return res.end(
      JSON.stringify({
        ...meta,
        object: "chat.completion",
        usage,
        choices: [{ index: 0, message, finish_reason: "stop" }],
      }),
    );
  }
  res.writeHead(200, { "Content-Type": "text/event-stream" });
  for (const [delta, finish_reason] of [
    [message, null],
    [{}, "stop"],
  ]) {
    const response = {
      ...meta,
      object: "chat.completion.chunk",
      choices: [{ index: 0, delta, finish_reason }],
      ...(finish_reason ? { usage } : {}),
    };
    res.write("data: " + JSON.stringify(response) + "\n\n");
  }
  res.end("data: [DONE]\n\n");
});
const start = async (server) => {
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  return "127.0.0.1:" + server.address().port;
};
const baseURL = "http://" + (await start(provider)) + "/v1";
const config = home + "/.config/opencode";
mkdirSync(config, { recursive: true });
writeFileSync(
  config + "/opencode.json",
  JSON.stringify({
    model: "local/" + model,
    enabled_providers: ["local"],
    provider: {
      local: {
        npm: "@ai-sdk/openai-compatible",
        name: "Local",
        options: { baseURL, apiKey: "fixture" },
        models: { [model]: { name: model } },
      },
    },
  }),
);
const acp = home + "/.dsh/profiles/acp";
mkdirSync(acp, { recursive: true });
writeFileSync(
  acp + "/cordis.patch.yml",
  JSON.stringify([
    {
      id: "llm-pi-ai",
      config: {
        providers: {
          local: {
            apiKeyEnv: "TEST_PROVIDER_KEY",
            api: "openai-completions",
            baseURL,
            models: [{ id: model }],
          },
        },
      },
    },
    { id: "acp", config: { provider: "local", model } },
  ]),
);
const platforms = ["opencode", "deepseek-harness", "cursor"];
const skill =
  "---\nname: mistyberry-check\ndescription: Check this workspace\n---\nRead the instructions.\n";
writeFileSync("skill.md", skill);
writeFileSync(
  "/tmp/mcp",
  [
    "#!/usr/bin/python3",
    "import json, sys",
    "for line in sys.stdin:",
    "    request = json.loads(line)",
    "    if 'id' not in request: continue",
    "    method = request['method']",
    "    if method == 'initialize':",
    "        result = dict(protocolVersion=request['params']['protocolVersion'],capabilities={'tools':{}},serverInfo=dict(name='local',version='1'))",
    "    else: result = {'tools':[]}",
    "    print(json.dumps(dict(jsonrpc='2.0',id=request['id'],result=result)),flush=True)",
  ].join("\n"),
  { mode: 0o700 },
);
function apply(skills, mcp) {
  writeFileSync("profile.json", JSON.stringify({ schema: 1, skills, mcp }));
  const plan = JSON.parse(cli("mistyberry-ai-runtime", "plan", "profile.json"));
  assert.ok(JSON.parse(cli("mistyberry-ai-runtime", "apply", "profile.json", plan.revision)).applied);
}
apply(
  [{ name: "mistyberry-check", source: "skill.md", targets: platforms }],
  [{ name: "local", command: "/tmp/mcp", args: [], targets: platforms }],
);
const skillFiles = [".config/opencode", ".dsh", ".cursor"].map(
  (dir) => home + "/" + dir + "/skills/mistyberry-check/SKILL.md",
);
for (const file of skillFiles) assert.equal(readFileSync(file, "utf8"), skill);
assert.equal(
  JSON.parse(readFileSync(home + "/.cursor/mcp.json", "utf8")).mcpServers.local.command,
  "/tmp/mcp",
);
const socket = "/tmp/ai-runtime.sock";
const key = randomBytes(32);
const runtime = spawn("mistyberry-ai-runtime", [], {
  env: {
    ...process.env,
    MISTYBERRY_APP_SOCKET: socket,
    MISTYBERRY_APP_INSTANCE_TOKEN: key.toString("hex"),
  },
  stdio: ["ignore", "ignore", "inherit"],
});
for (let n = 0; !existsSync(socket); n++) {
  assert.ok(n < 200 && runtime.exitCode === null);
  await pause(25);
}
// 内置 WebSocket 客户端只支持 TCP。此中转限制为隔离命名空间内的回环地址。
const proxy = listen((client) => {
  const target = createConnection(socket);
  client.on("error", () => target.destroy());
  target.on("error", () => client.destroy());
  client.pipe(target).pipe(client);
});
const url = "ws://" + (await start(proxy)) + "/runtime/v1";
const sign = (direction, challenge, nonce) =>
  createHmac("sha256", key)
    .update(Buffer.from([direction]))
    .update(challenge)
    .update(nonce)
    .digest();

async function invoke(engine, params) {
  const child = spawn(engine === "opencode" ? "opencode" : "dsh", ["acp"], {
    stdio: ["pipe", "pipe", "inherit"],
  });
  const ws = new WebSocket(url);
  ws.binaryType = "arraybuffer";
  const events = [];
  const methods = [];
  try {
    await once(ws, "open");
    const challenge = randomBytes(32);
    ws.send(challenge);
    const [auth] = await once(ws, "message");
    const proof = Buffer.from(auth.data);
    const nonce = proof.subarray(0, 32);
    assert.deepEqual(proof.subarray(32), sign(1, challenge, nonce));
    ws.send(sign(2, challenge, nonce));
    const send = (frame) => ws.send(JSON.stringify(frame));
    const result = await new Promise((resolve, reject) => {
      ws.onclose = () => reject(new Error("Runtime closed before reply"));
      ws.onmessage = ({ data }) => {
        const frame = JSON.parse(data);
        if (frame.rpc) {
          methods.push(frame.rpc.method);
          if (
            engine === "deepseek-harness" &&
            params.operation === "turn" &&
            ["session/new", "session/resume"].includes(frame.rpc.method)
          ) {
            assert.deepEqual(frame.rpc.params.mcpServers, [
              { name: "local", command: "/tmp/mcp", args: [], env: [] },
            ]);
          }
          child.stdin.write(JSON.stringify(frame.rpc) + "\n");
        } else if (frame.event) events.push(frame.event);
        else if (frame.result) resolve(frame.result);
        else reject(new Error(JSON.stringify(frame)));
      };
      createInterface({ input: child.stdout }).on("line", (line) => {
        if (ws.readyState === WebSocket.OPEN) send({ rpc: JSON.parse(line) });
      });
      child.on("exit", () => reject(new Error(engine + " disconnected")));
      send({ engine, cwd, ...params });
    });
    return { result, events, methods };
  } finally {
    ws.close();
    if (child.exitCode === null && child.signalCode === null) {
      child.kill();
      await once(child, "exit");
    }
  }
}
try {
  for (const engine of ["opencode", "deepseek-harness"]) {
    const { result: catalog } = await invoke(engine, {
      operation: "discovery",
      captured: new Date().toISOString(),
    });
    const id = engine === "opencode" ? "local/" + model : JSON.stringify(["local", model]);
    assert.equal(catalog.engine, engine);
    if (engine === "opencode")
      assert.ok(catalog.commands.some((cmd) => cmd.name === "mistyberry-check"));
    assert.ok(catalog.models.some((m) => m.id === id));
    assert.equal(catalog.modes.includes("plan"), engine === "opencode");
    const turn = {
      operation: "turn",
      cleanroom: false,
      actorHome: home,
      model: id,
      mode: "default",
    };
    let thread;
    for (const prompt of ["first check", "second check"]) {
      const mode = engine === "opencode" && !thread ? "plan" : "default";
      const { result, events, methods } = await invoke(engine, { ...turn, mode, prompt, thread });
      assert.equal(
        events
          .filter((e) => e.kind === "assistant")
          .map((e) => e.content)
          .join(""),
        "MistyBerry OK",
      );
      assert.ok(result.session);
      if (thread) {
        assert.ok(methods.includes("session/resume"));
        assert.equal(result.session, thread);
      }
      thread = result.session;
    }
    assert.ok(
      requests.some(
        (messages) =>
          JSON.stringify(messages).includes("first check") &&
          JSON.stringify(messages).includes("second check"),
      ),
    );
    const request = { workspaceId: "workspace", engine, threadId: thread, action: "read" };
    const { result: history } = await invoke(engine, { operation: "catalog", request });
    assert.equal(history.entry.externalId, thread);
    if (engine === "opencode") {
      assert.ok(history.canLoad && history.canFork);
      assert.ok(
        history.messages.some((row) => row.role === "assistant" && row.text.includes("MistyBerry OK")),
      );
      const { result: fork } = await invoke(engine, {
        operation: "catalog",
        request: { ...request, action: "fork", revision: history.revision },
      });
      assert.notEqual(fork.entry.externalId, thread);
    } else {
      assert.equal(history.canLoad, false);
      assert.equal(history.canFork, false);
      assert.deepEqual(history.messages, []);
    }
    requests.length = 0;
    console.log(engine, "discovery, prompt, cross-process resume and history passed");
  }
  assert.match(cli("cursor-agent", "status"), /not logged in/i);
  const cursor = spawn("cursor-agent", ["acp"], { stdio: ["pipe", "pipe", "inherit"] });
  const responses = createInterface({ input: cursor.stdout })[Symbol.asyncIterator]();
  async function ask(id, method, params) {
    cursor.stdin.write(JSON.stringify({ jsonrpc: "2.0", id, method, params }) + "\n");
    for (;;) {
      const frame = JSON.parse((await responses.next()).value);
      if (frame.id === id) return frame;
    }
  }
  const { result } = await ask(1, "initialize", { protocolVersion: 1, clientCapabilities: {} });
  assert.equal(result.protocolVersion, 1);
  assert.ok(result.authMethods.some((m) => m.id === "cursor_login"));
  assert.match((await ask(2, "session/new", { cwd, mcpServers: [] })).error.message, /auth/i);
  cursor.kill();
  apply([], []);
  for (const file of skillFiles) assert.ok(!existsSync(file));
  assert.equal(JSON.parse(readFileSync(config + "/opencode.json", "utf8")).model, "local/" + model);
  console.log("cursor handshake and unauthenticated refusal passed");
} finally {
  runtime.kill();
  proxy.close();
  provider.close();
}
