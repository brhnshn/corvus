CREATE TABLE mcp_connections (
    id TEXT PRIMARY KEY,
    token_hash TEXT NOT NULL UNIQUE,
    owner_id TEXT NOT NULL,
    revision INTEGER NOT NULL,
    revoked INTEGER NOT NULL DEFAULT 0,
    expires INTEGER NOT NULL,
    policy TEXT NOT NULL
);
CREATE TABLE mcp_approvals (
    id TEXT PRIMARY KEY,
    connection_id TEXT NOT NULL REFERENCES mcp_connections(id),
    revision INTEGER NOT NULL,
    digest TEXT NOT NULL,
    expires INTEGER NOT NULL,
    approved INTEGER NOT NULL DEFAULT 0,
    request TEXT NOT NULL,
    UNIQUE(connection_id, revision, digest)
);
CREATE TABLE mcp_audit (
    seq INTEGER PRIMARY KEY,
    entry TEXT NOT NULL
);
CREATE TRIGGER mcp_user_deleted AFTER DELETE ON users BEGIN
    UPDATE mcp_connections SET revoked=1 WHERE owner_id=OLD.id;
END;
CREATE TRIGGER mcp_user_demoted AFTER UPDATE OF role ON users WHEN NEW.role<>'admin' BEGIN
    UPDATE mcp_connections SET revoked=1 WHERE owner_id=OLD.id;
END;
CREATE TRIGGER mcp_bootstrap_ended AFTER INSERT ON users BEGIN
    UPDATE mcp_connections SET revoked=1 WHERE owner_id='';
END;
ALTER TABLE automations ADD COLUMN mcp_id TEXT REFERENCES mcp_connections(id);
ALTER TABLE automations ADD COLUMN mcp_revision INTEGER;
