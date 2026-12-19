CREATE TABLE hub_setup (
    singleton INTEGER PRIMARY KEY CHECK(singleton = 1),
    step INTEGER NOT NULL CHECK(step BETWEEN 0 AND 6),
    revision INTEGER NOT NULL,
    permissions INTEGER NOT NULL,
    code_digest BLOB,
    expires INTEGER,
    attempts INTEGER NOT NULL DEFAULT 0
);
-- A preexisting user database must never become claimable on upgrade.
INSERT INTO hub_setup(singleton, step, revision, permissions)
SELECT 1, CASE WHEN EXISTS (SELECT 1 FROM users) THEN 0 ELSE 1 END, 0, 0;
