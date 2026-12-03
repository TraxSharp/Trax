-- The work queue entries a state machine's invoking states queued, by train, starter and time: what the decision budget
-- counts on every write that enters a deciding state, the entries of the train that asks decisions that one user
-- (by starter_hash, 082) or the system-owned instances (no starter_hash) queued in the last window. Partial, so it holds
-- only the entries a machine queued.
--
-- Built CONCURRENTLY, because work_queue takes an insert for every queued run and a plain build blocks them until it
-- finishes (effect/0014).
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_work_queue_invoked_train_starter
    ON trax.work_queue (train_name, starter_hash, created_at)
    WHERE invoking_machine IS NOT NULL;
