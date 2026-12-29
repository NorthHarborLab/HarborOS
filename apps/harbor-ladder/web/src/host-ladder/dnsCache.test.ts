import { expect, it } from "vitest";
import { dnsRows, type DnsRecord } from "./dnsCache";

const records: DnsRecord[] = [
  { host: "one.test", type: "A", addresses: ["8.8.4.4"], ttl: 3, hits: 2 },
  { host: "one.test", type: "AAAA", addresses: ["2001:db8::4", "2001:db8::8"], ttl: 15, hits: 9 },
];

it("按域名、地址及记录类型筛选，不混用同域名的双栈记录", () => {
  expect(dnsRows(records, " ONE ", 0).map((x) => x.id)).toEqual(["one.test/A", "one.test/AAAA"]);
  expect(dnsRows(records, "DB8::8", 0)[0]?.hits).toBe(9);
  expect(dnsRows(records, "aaaa", 0)).toHaveLength(1);
  expect(dnsRows(records, "other", 0)).toEqual([]);
});

it("TTL 按快照单调递减，到期不再展示", () => {
  expect(dnsRows(records, "", 2.5)[0]?.ttl).toBe(1);
  expect(dnsRows(records, "", 3)[0]?.type).toBe("AAAA");
  expect(dnsRows(records, "", 15)).toEqual([]);
  expect(records[0]?.ttl).toBe(3);
});
