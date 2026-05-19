CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE speakers (
    speaker_id      TEXT PRIMARY KEY,
    full_name       TEXT NOT NULL,
    short_name      TEXT,
    birth_date      DATE,
    image_url       TEXT,
    metadata        JSONB DEFAULT '{}',
    created_at      TIMESTAMP DEFAULT NOW()
);

CREATE TABLE affiliations (
    id              BIGSERIAL PRIMARY KEY,
    speaker_id      TEXT REFERENCES speakers(speaker_id) ON DELETE CASCADE,
    org_id          TEXT NOT NULL,
    org_name        TEXT,
    role            TEXT,
    from_date       DATE NOT NULL,
    to_date         DATE,
    created_at      TIMESTAMP DEFAULT NOW(),

    UNIQUE (speaker_id, org_id, from_date)
);

CREATE TABLE segments (
    id                  BIGSERIAL PRIMARY KEY,
    segment_id          TEXT UNIQUE NOT NULL,
    file_name           TEXT NOT NULL,
    session_date        DATE NOT NULL,
    u_id                TEXT,
    speaker_id          TEXT REFERENCES speakers(speaker_id),
    role                TEXT NOT NULL,
    text                TEXT NOT NULL,
    embedding           VECTOR(1024), 
    prev_segment_ids    TEXT[],
    next_segment_ids    TEXT[],
    is_failed           BOOLEAN NOT NULL DEFAULT FALSE,
    metadata            JSONB DEFAULT '{}',
    created_at          TIMESTAMP DEFAULT NOW()
);

CREATE TABLE ingestion_log (
    id              BIGSERIAL PRIMARY KEY,
    file_name       TEXT NOT NULL,
    segments_count  INTEGER,
    status          TEXT DEFAULT 'success',
    error           TEXT,
    started_at      TIMESTAMP DEFAULT NOW(),
    finished_at     TIMESTAMP
);

CREATE INDEX idx_segments_session_date ON segments(session_date);
CREATE INDEX idx_segments_speaker_id   ON segments(speaker_id);
CREATE INDEX idx_segments_file_name    ON segments(file_name);

CREATE INDEX idx_segments_embedding
    ON segments
    USING hnsw (embedding vector_cosine_ops)
    WITH (m = 16, ef_construction = 64);