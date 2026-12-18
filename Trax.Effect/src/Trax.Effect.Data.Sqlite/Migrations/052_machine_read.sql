-- Every read of a state-machine instance by someone other than its owner: Postgres 093, which says what each column
-- holds.
CREATE TABLE IF NOT EXISTS machine_read (
    id INTEGER NOT NULL CONSTRAINT pk_machine_read PRIMARY KEY AUTOINCREMENT,
    machine TEXT NOT NULL,
    instance_id TEXT NOT NULL,
    draft_row_id INTEGER NOT NULL,
    owner_key TEXT NOT NULL,
    reader_key TEXT NOT NULL,
    via TEXT NOT NULL,
    read_at TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_machine_read_owner ON machine_read (owner_key, read_at);
CREATE INDEX IF NOT EXISTS ix_machine_read_reader ON machine_read (reader_key, read_at);
