import { describe, expect, it } from "vitest";
import { disks } from "./preview";
import { diskActions, diskSegments, diskVolumes, writable } from "./layout";

describe("设备详情范围", () => {
  it("系统盘与分区即便有写权限也不显示写操作", () => {
    const root = disks[0]!;
    expect(root.protectionReasons.length).toBeGreaterThan(100);
    for (const device of [root, ...root.children]) {
      expect(writable(device)).toBe(false);
      expect(
        diskActions(device, {
          permissions: {
            canFormat: true,
            canPartition: true,
            canMount: true,
            canLuksKeyslot: true,
          },
          capabilities: { cryptsetupAvailable: true },
        }),
      ).toEqual([]);
    }
  });
  it("按起始位置重排分区，保留空闲区与对齐边界", () => {
    const root = disks[0]!;
    expect(
      diskSegments({ ...root, children: root.children.slice().reverse() }).map((s) => s.device),
    ).toEqual(root.children);
    const data = disks[1]!;
    expect(diskSegments(data).map((s) => s.region)).toEqual([null, data.freeRegions[0]]);
  });
  it("整盘加密、分区加密按路径精确归属，不混入同前缀和阵列设备", () => {
    const paths = ["/dev/sdb", "/dev/sda1", "/dev/sda10", "/dev/md0"];
    const volumes = paths.map((backingDevicePath) => ({ version: 2, backingDevicePath }));
    expect(diskVolumes(disks[1]!, volumes)).toEqual([volumes[1]]);
    expect(diskVolumes(disks[2]!, volumes)).toEqual([volumes[0]]);
    expect(diskSegments(disks[2]!)[0]?.device).toBe(disks[2]);
    expect(diskVolumes(disks[1]!, [{ ...volumes[1]!, version: 1 }])).toEqual([]);
  });
});
