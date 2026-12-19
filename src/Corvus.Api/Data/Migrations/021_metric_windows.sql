-- Older releases stored the sum of rates without a sample count. Assume a full
-- hour for those rows only. Preserve sums when joining previously split hours.
-- Preserve original conflicting rows for reconciliation, including their historical IDs.
CREATE TABLE metric_legacy_hours AS
SELECT * FROM system_metrics_1h
WHERE (system_id, recorded_at) IN (
    SELECT system_id, recorded_at FROM system_metrics_1h
    GROUP BY system_id, recorded_at HAVING COUNT(*) > 1
);
CREATE TABLE metric_legacy_minutes AS
SELECT * FROM system_metrics_1m
WHERE (system_id, recorded_at) IN (
    SELECT system_id, recorded_at FROM system_metrics_1m
    GROUP BY system_id, recorded_at HAVING COUNT(*) > 1
);

CREATE TRIGGER remove_legacy_metrics AFTER DELETE ON systems
BEGIN
    DELETE FROM metric_legacy_hours WHERE system_id = OLD.id;
    DELETE FROM metric_legacy_minutes WHERE system_id = OLD.id;
END;

CREATE TEMP TABLE merged_hours AS
SELECT system_id, recorded_at, AVG(cpu_avg) AS cpu_avg, MAX(cpu_max) AS cpu_max,
       CAST(AVG(ram_used_avg) AS INTEGER) AS ram_used_avg,
       CAST(AVG(disk_used_avg) AS INTEGER) AS disk_used_avg,
       SUM(network_rx_total) AS rx, SUM(network_tx_total) AS tx
FROM metric_legacy_hours GROUP BY system_id, recorded_at;

DELETE FROM system_metrics_1h
WHERE (system_id, recorded_at) IN (SELECT system_id, recorded_at FROM merged_hours);
INSERT INTO system_metrics_1h (system_id, recorded_at, cpu_avg, cpu_max, ram_used_avg, disk_used_avg, network_rx_total, network_tx_total)
SELECT * FROM merged_hours;
DROP TABLE merged_hours;

ALTER TABLE system_metrics_1h ADD COLUMN sample_count INTEGER NOT NULL DEFAULT 60;
ALTER TABLE system_metrics_1h ADD COLUMN sample_count_estimated INTEGER NOT NULL DEFAULT 0;
UPDATE system_metrics_1h SET sample_count_estimated = 1;
CREATE UNIQUE INDEX uq_metric_hour ON system_metrics_1h(system_id, recorded_at);

DELETE FROM system_metrics_1m WHERE id IN (
    SELECT id FROM metric_legacy_minutes WHERE id NOT IN
        (SELECT MAX(id) FROM metric_legacy_minutes GROUP BY system_id, recorded_at)
);
CREATE UNIQUE INDEX uq_metric_minute ON system_metrics_1m(system_id, recorded_at);
