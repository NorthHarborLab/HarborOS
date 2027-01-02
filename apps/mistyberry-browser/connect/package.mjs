// Linux enterprise force installation requires a CRX3. Only the signed CRX and
// public extension ID enter Docker. The one-build key never leaves this process.
import { createHash, generateKeyPairSync, sign, verify } from "node:crypto";
import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
const dst = process.argv[2];
const read = (name) => readFileSync(join(dst, name));
const write = (name, data) => writeFileSync(join(dst, name), data);
const lock = new URL("./docker-proof.json", import.meta.url);
const fresh = process.argv[3] === "--renew";
const pair = fresh ? generateKeyPairSync("rsa", { modulusLength: 2048 }) : null;
const record = fresh ? {} : JSON.parse(readFileSync(lock));
const der = pair
  ? pair.publicKey.export({ type: "spki", format: "der" })
  : Buffer.from(record.key, "base64");
const digest = createHash("sha256").update(der).digest().subarray(0, 16);
const id = [...digest.toString("hex")]
  .map((c) => String.fromCharCode(97 + parseInt(c, 16)))
  .join("");
function u32(value) {
  const field = Buffer.alloc(4);
  field.writeUInt32LE(value);
  return field;
}
function varint(n) {
  const bytes = [];
  while (n >= 128) {
    bytes.push(128 | (n & 127));
    n >>>= 7;
  }
  return Buffer.from([...bytes, n]);
}
function field(tag, bytes) {
  return Buffer.concat([varint(8 * tag + 2), varint(bytes.length), bytes]);
}
const payload = read("connect.zip");
const data = field(1, digest);
const signed = Buffer.concat([Buffer.from("CRX3 SignedData\0"), u32(data.length), data, payload]);
const proof = pair
  ? sign("sha256", signed, pair.privateKey)
  : Buffer.from(record.signature, "base64");
if (!verify("sha256", signed, { key: der, type: "spki", format: "der" }, proof))
  throw Error("Connect payload changed. Review it and renew docker-proof.json before releasing.");
if (fresh)
  writeFileSync(
    lock,
    JSON.stringify({ key: der.toString("base64"), signature: proof.toString("base64") }, null, 2) +
      "\n",
  );
const header = Buffer.concat([
  field(2, Buffer.concat([field(1, der), field(2, proof)])),
  field(10000, data),
]);
write(
  "connect.b64",
  Buffer.concat([Buffer.from("Cr24"), u32(3), u32(header.length), header, payload]).toString(
    "base64",
  ),
);
const base = "file:///opt/mistyberry-connect/";
const { version } = JSON.parse(readFileSync(new URL("./manifest.json", import.meta.url)));
write(
  "connect.xml",
  '<gupdate xmlns="http://www.google.com/update2/response" protocol="2.0"><app appid="' +
    id +
    '"><updatecheck codebase="' +
    base +
    'connect.crx" version="' +
    version +
    '"/></app></gupdate>',
);
write(
  "native.json",
  JSON.stringify({
    name: "org.mistyberry.connect",
    description: "MistyBerry Browser Connect",
    path: "/usr/local/bin/mistyberry-connect",
    type: "stdio",
    allowed_origins: ["chrome-extension://" + id + "/"],
  }),
);
const policy = JSON.parse(read("chromium-managed-policy.json"));
delete policy.ExtensionInstallBlocklist;
Object.assign(policy, {
  ExtensionInstallForcelist: [id + ";" + base + "connect.xml"],
  ExtensionDeveloperModeSettings: 1,
  NativeMessagingBlocklist: ["*"],
  NativeMessagingAllowlist: ["org.mistyberry.connect"],
  NativeMessagingUserLevelHosts: false,
  ExtensionSettings: {
    [id]: {
      toolbar_pin: "force_pinned",
      installation_mode: "force_installed",
      update_url: base + "connect.xml",
      override_update_url: true,
    },
  },
});
write("chromium-managed-policy.json", JSON.stringify(policy));
