ALTER TABLE services ADD COLUMN missing_since TEXT;

-- The deployment journal and audit entries share the same SQLite statement.
CREATE TRIGGER audit_deployment_started AFTER INSERT ON deployments
BEGIN
    INSERT INTO activity_logs(id, actor_username, action_type, category, target_resource, created_at)
    VALUES ('deploy-start:' || NEW.id, NEW.triggered_by, 'deployment_started', 'deployment', NEW.target_name, NEW.created_at);
END;
CREATE TRIGGER audit_deployment_finished AFTER UPDATE OF status ON deployments
WHEN NEW.status IN ('success','failed','rolled_back','cancelled') AND NEW.status <> OLD.status
BEGIN
    INSERT INTO activity_logs(id, actor_username, action_type, category, target_resource, created_at)
    VALUES (lower(hex(randomblob(16))), NEW.triggered_by, 'deployment_' || NEW.status, 'deployment', NEW.target_name,
            COALESCE(NEW.completed_at, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')));
END;
