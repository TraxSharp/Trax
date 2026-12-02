-- See the Postgres migration of the same name: the entries a state machine's invoking states queued, by train,
-- starter and time, which the decision budget counts.
CREATE INDEX IF NOT EXISTS ix_work_queue_invoked_train_starter
    ON work_queue (train_name, starter_hash, created_at)
    WHERE invoking_machine IS NOT NULL;
