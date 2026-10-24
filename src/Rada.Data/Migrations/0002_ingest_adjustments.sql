-- Adjustments found while writing the ingest stages against the full data.

-- Ten persons changed their name: keep every dated spelling. Twenty birth dates are year-only.
ALTER TABLE persons ADD COLUMN birth_year smallint;

CREATE TABLE person_names (
    person_id   text     NOT NULL REFERENCES persons ON DELETE CASCADE,
    ord         smallint NOT NULL,
    surname     text     NOT NULL,
    forename    text     NOT NULL,
    patronymic  text,
    short_key   text     NOT NULL,
    from_date   date,
    to_date     date,
    PRIMARY KEY (person_id, ord)
);
CREATE INDEX person_names_short_key_idx ON person_names (short_key);

-- A deputy who changed surname has two roll-call ids, and the person links to both.
ALTER TABLE person_links DROP CONSTRAINT person_links_pkey;
ALTER TABLE person_links ADD PRIMARY KEY (person_id, rada_id);

ALTER TABLE org_relations ADD COLUMN term text;

-- Inline stage directions ("(Шум у залі)") are attached to the paragraph they interrupt.
ALTER TABLE stage_notes ADD COLUMN segment_id text REFERENCES segments ON DELETE CASCADE;

-- Re-ingesting a changed sitting replaces its paragraphs; an anchor into them is recomputed by `align`.
ALTER TABLE vote_events DROP CONSTRAINT vote_events_anchor_segment_id_fkey;
ALTER TABLE vote_events ADD FOREIGN KEY (anchor_segment_id) REFERENCES segments ON DELETE SET NULL;

-- A question can be visited several times a day (a bill and its alternatives are debated
-- together), so chronology events are numbered within the day, not within the question.
DROP TABLE chron_events;
CREATE TABLE chron_events (
    event_date     date      NOT NULL,
    ord            integer   NOT NULL,
    question_id    bigint    NOT NULL,          -- not a FK: 16 chronology questions are missing from the agenda dictionary
    at             timestamp NOT NULL,
    kind           text      NOT NULL CHECK (kind IN ('speech', 'vote', 'registration', 'open_vote', 'other')),
    name           text      NOT NULL,
    short_key      text,                        -- speeches only: Rada.Core.Names.ShortNameKey
    vote_event_id  integer,
    PRIMARY KEY (event_date, ord)
);
CREATE INDEX chron_events_question_idx ON chron_events (question_id);
CREATE INDEX chron_events_vote_idx ON chron_events (vote_event_id);

-- Incremental ingest: a source file whose SHA-256 has not changed is not read again.
CREATE TABLE ingested_files (
    source       text        NOT NULL,          -- parlamint | rada
    path         text        NOT NULL,          -- relative to the data directory, forward slashes
    sha256       text        NOT NULL,
    ingested_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (source, path)
);
