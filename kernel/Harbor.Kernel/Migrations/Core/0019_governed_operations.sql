CREATE TABLE governed_operations(
 ticket INTEGER PRIMARY KEY REFERENCES governance_consent_tickets(id),
 actor INTEGER NOT NULL, app TEXT NOT NULL, version TEXT NOT NULL,
 operation_id TEXT NOT NULL, batch TEXT NOT NULL, target_version TEXT NOT NULL,
 input_digest TEXT NOT NULL, cost_micros INTEGER NOT NULL CHECK(cost_micros>=0),
 ttl INTEGER NOT NULL, dispatched_at INTEGER, settled_micros INTEGER,
 UNIQUE(actor,app,operation_id)
);
CREATE TABLE operation_journal(
 seq INTEGER PRIMARY KEY AUTOINCREMENT,
 ticket INTEGER NOT NULL REFERENCES governed_operations(ticket),
 state TEXT NOT NULL, at_ms INTEGER NOT NULL, recorded INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX operation_by_ticket ON operation_journal(ticket,seq);
CREATE INDEX operation_missing ON operation_journal(seq) WHERE recorded=0;
CREATE TRIGGER operation_requested AFTER INSERT ON governed_operations BEGIN
 INSERT INTO operation_journal(ticket,state,at_ms)
 SELECT id,status,created_at_ms FROM governance_consent_tickets WHERE id=NEW.ticket;
END;
CREATE TRIGGER operation_changed AFTER UPDATE OF status ON governance_consent_tickets
 WHEN NEW.status<>OLD.status AND EXISTS(SELECT 1 FROM governed_operations WHERE ticket=NEW.id) BEGIN
 INSERT INTO operation_journal(ticket,state,at_ms) VALUES(NEW.id,NEW.status,CAST(unixepoch('subsec')*1000 AS INTEGER));
END;
-- 人工对账只引用外部凭证摘要, 不保存凭证原文
CREATE TABLE operation_resolutions(
 ticket INTEGER PRIMARY KEY REFERENCES governed_operations(ticket),
 reviewer INTEGER NOT NULL, proof_digest TEXT NOT NULL, decided_at_ms INTEGER NOT NULL
);
