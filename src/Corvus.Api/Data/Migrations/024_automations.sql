CREATE TABLE automations (
    id TEXT PRIMARY KEY,
    system_id TEXT NOT NULL,
    container_id TEXT NOT NULL CHECK(length(container_id)=64),
    action TEXT NOT NULL CHECK(action IN ('start','restart')),
    interval_minutes INTEGER NOT NULL,
    daily_minute INTEGER NOT NULL,
    owner TEXT NOT NULL,
    enabled INTEGER NOT NULL DEFAULT 0,
    due INTEGER NOT NULL,
    revision INTEGER NOT NULL DEFAULT 1,
    UNIQUE(system_id,container_id),
    CHECK((interval_minutes BETWEEN 5 AND 10080 AND daily_minute=-1)
       OR (interval_minutes=0 AND daily_minute BETWEEN 0 AND 1439))
);
CREATE INDEX automations_due ON automations(enabled,due);

CREATE TABLE automation_runs (
    id TEXT PRIMARY KEY,
    task_id TEXT NOT NULL REFERENCES automations(id) ON DELETE CASCADE,
    actor TEXT NOT NULL,
    manual INTEGER NOT NULL,
    started INTEGER NOT NULL,
    finished INTEGER,
    outcome TEXT NOT NULL
);
CREATE INDEX automation_history ON automation_runs(task_id, started DESC);
CREATE UNIQUE INDEX automation_single_run ON automation_runs(task_id) WHERE finished IS NULL;
CREATE TRIGGER remove_system_automations AFTER DELETE ON systems
BEGIN
    DELETE FROM automations WHERE system_id=OLD.id;
END;

-- Revoked accounts must not pass scheduled work to a future account with the same name.
CREATE TRIGGER automations_user_deleted AFTER DELETE ON users
BEGIN
    INSERT INTO activity_logs(id,actor_username,action_type,category,target_resource,system_id,created_at)
        SELECT lower(hex(randomblob(16))),'system','automation_revoked','automation',id,system_id,strftime('%Y-%m-%dT%H:%M:%fZ','now')
        FROM automations WHERE owner=OLD.username COLLATE NOCASE AND enabled=1;
    UPDATE automations SET enabled=0,revision=revision+1 WHERE owner=OLD.username COLLATE NOCASE AND enabled=1;
END;
CREATE TRIGGER automations_user_demoted AFTER UPDATE OF role ON users WHEN NEW.role<>'admin'
BEGIN
    INSERT INTO activity_logs(id,actor_username,action_type,category,target_resource,system_id,created_at)
        SELECT lower(hex(randomblob(16))),'system','automation_revoked','automation',id,system_id,strftime('%Y-%m-%dT%H:%M:%fZ','now')
        FROM automations WHERE owner=OLD.username COLLATE NOCASE AND enabled=1;
    UPDATE automations SET enabled=0,revision=revision+1 WHERE owner=OLD.username COLLATE NOCASE AND enabled=1;
END;
