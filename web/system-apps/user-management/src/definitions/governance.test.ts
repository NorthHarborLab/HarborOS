import { describe, expect, it, vi } from "vitest";
import { revokeRecord, queryRecords } from "../api";
import {
  accessFor,
  detailFields,
  governanceColumns,
  projectRecord,
  type GovernanceRecord,
} from "./governance";
import { rowActions } from "./rowActions";

const row = { id: "100", editableFields: ["isActive"] };
const actions = {
  read: true,
  edit: true,
  create: false,
  "create-highest": false,
  unlock: true,
  "reset-password": true,
  "reset-mfa": true,
  archive: true,
};
const enabled = { read: true, revoke: true, fields: ["sourceIp", "step", "name", "revokedAt"] };
const none = { read: false, revoke: false, fields: [] };
const record: GovernanceRecord = {
  id: "102",
  accountId: row.id,
  editableFields: [],
  revokedAt: null,
  username: "restricted",
  sourceIp: "192.0.2.1",
};
describe("user row actions", () => {
  it("keeps editable actions inline and orders secondary actions by permission", () => {
    const result = rowActions(row, actions, { sessions: enabled, devices: enabled });
    expect(result.edit && result.toggle).toBe(true);
    expect(result.more.map((item) => item.key)).toEqual([
      "sessions",
      "devices",
      "unlock",
      "reset-password",
      "reset-mfa",
      "archive",
    ]);
  });
  it("does not show a menu with no permitted actions", () => {
    expect(
      rowActions(
        { ...row, editableFields: [] },
        {
          ...actions,
          edit: false,
          archive: false,
          unlock: false,
          "reset-password": false,
          "reset-mfa": false,
        },
        { sessions: none, devices: none },
      ),
    ).toEqual({ edit: false, toggle: false, more: [] });
  });
  it("excludes sensitive actions and activation for archived users", () => {
    const result = rowActions({ ...row, isArchived: true }, actions, {
      sessions: none,
      devices: enabled,
    });
    expect(result.toggle).toBe(false);
    expect(result.edit).toBe(false);
    expect(result.more.map((item) => item.key)).toEqual(["devices"]);
  });
});
describe("account governance", () => {
  it("requires the matching read entry and honors updated field visibility", () => {
    const read = {
      resource: "identity.session",
      action: "read",
      resourceFields: ["step", "sourceIp"],
      visibleFields: ["step"],
      editableFields: [],
      plaintextFields: [],
      querySchema: null,
    };
    const revoke = { ...read, action: "revoke" };
    const snapshot = { version: "1", entries: [read, revoke] };
    expect(accessFor(snapshot, "sessions")).toEqual({ read: true, revoke: true, fields: ["step"] });
    expect(accessFor(snapshot, "devices")).toEqual(none);
    expect(accessFor({ ...snapshot, entries: [revoke] }, "sessions")).toEqual(none);
  });
  it.each(["sessions", "devices"] as const)(
    "requests the exact account page for %s and adapts its real total",
    async (kind) => {
      const users = { sessions: vi.fn(), devices: vi.fn() };
      users[kind].mockResolvedValue({ items: [record], total: 45 });
      const page = await queryRecords(users, kind, row.id, ["revokedAt"], {
        currentPage: 3,
        pageSize: 20,
      });
      expect(users[kind]).toHaveBeenCalledExactlyOnceWith({
        accountId: row.id,
        page: 3,
        pageSize: 20,
      });
      expect(page).toEqual({
        result: [{ id: "102", editableFields: [], revokedAt: null }],
        page: { total: 45 },
      });
    },
  );
  it("clears projected fields on withdrawal and prevents revocation with read access alone", async () => {
    const users = { revokeSession: vi.fn(), revokeDevice: vi.fn() };
    for (const kind of ["sessions", "devices"] as const) {
      const projected = projectRecord({ ...record, name: "设备" }, []);
      expect(detailFields(projected, [])).toEqual([]);
      expect(governanceColumns(kind, [], [projected]).map((column) => column.field)).toEqual([
        "actions",
      ]);
      expect(await revokeRecord(users, kind, record, { ...enabled, revoke: false })).toBe(false);
    }
    expect(users.revokeSession).not.toHaveBeenCalled();
    expect(users.revokeDevice).not.toHaveBeenCalled();
  });
  it("rejects a server response for another account", async () => {
    const users = {
      sessions: vi.fn().mockResolvedValue({ items: [record], total: 1 }),
      devices: vi.fn(),
    };
    await expect(queryRecords(users, "sessions", "101", [])).rejects.toThrow(/不匹配/);
  });
  it("intersects granted and returned fields without showing transport IDs", () => {
    const projected = projectRecord(record, enabled.fields);
    expect(detailFields(projected, enabled.fields).map((field) => field.key)).toEqual([
      "sourceIp",
      "revokedAt",
    ]);
    expect(
      governanceColumns("sessions", enabled.fields, [projected]).map((col) => col.field),
    ).toEqual(["sourceIp", "revokedAt", "actions"]);
    expect(
      governanceColumns("devices", ["name"], [{ ...projected, name: "workstation" }]).map(
        (col) => col.field,
      ),
    ).toEqual(["name", "actions"]);
  });
  it.each(["sessions", "devices"] as const)(
    "revokes only an active authorized %s record",
    async (kind) => {
      const users = { revokeSession: vi.fn(), revokeDevice: vi.fn() };
      const call = kind === "sessions" ? users.revokeSession : users.revokeDevice;
      call.mockResolvedValue({ id: record.id });
      expect(await revokeRecord(users, kind, record, none)).toBe(false);
      expect(
        await revokeRecord(users, kind, { ...record, revokedAt: "2026-01-01T00:00:00Z" }, enabled),
      ).toBe(false);
      expect(await revokeRecord(users, kind, record, enabled)).toBe(true);
      expect(call).toHaveBeenCalledExactlyOnceWith(record.id);
      call.mockResolvedValue({ id: "999" });
      await expect(revokeRecord(users, kind, record, enabled)).rejects.toThrow(/不一致/);
      call.mockRejectedValue(Object.assign(new Error("拒绝"), { status: 403 }));
      await expect(revokeRecord(users, kind, record, enabled)).rejects.toMatchObject({
        status: 403,
      });
    },
  );
});
