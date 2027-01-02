// One request at a time. The parent owns the process, its lifetime and the account boundary.
// Little-endian u32: bytes, request number, flags. Replies carry their own size and the request number.
export async function serve(limit, infer) {
  const header = Buffer.alloc(12);
  let payload;
  let used = 0;
  const idle = setTimeout(() => process.exit(0), 120_000);
  idle.unref();
  try {
    for await (const chunk of process.stdin) {
      let offset = 0;
      while (offset < chunk.length) {
        const target = payload ?? header;
        const count = chunk.copy(target, used, offset, offset + target.length - used);
        chunk.fill(0, offset, offset + count);
        used += count;
        offset += count;
        if (used !== target.length) continue;
        used = 0;
        if (!payload) {
          const length = header.readUInt32LE(0);
          if (length === 0 || length > limit) throw Error("frame");
          idle.refresh();
          payload = Buffer.alloc(length);
          continue;
        }
        const result = await infer(payload, header.readUInt32LE(8));
        payload.fill(0);
        payload = undefined;
        const body = JSON.stringify(result);
        const size = Buffer.byteLength(body);
        if (size > 128 * 1024) throw Error("result");
        const response = Buffer.alloc(8 + size);
        response.writeUInt32LE(size);
        response.writeUInt32LE(header.readUInt32LE(4), 4);
        response.write(body, 8);
        await new Promise((resolve, reject) => {
          process.stdout.write(response, (err) => (err ? reject(err) : resolve()));
        });
        response.fill(0);
        idle.refresh();
      }
    }
    if (payload || used) throw Error("incomplete");
  } catch {
    // A partial frame or a failed model must never satisfy the next request.
    process.exit(1);
  } finally {
    clearTimeout(idle);
  }
}
