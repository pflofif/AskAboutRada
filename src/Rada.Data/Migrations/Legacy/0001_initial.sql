-- Ingest schema: sources, people and organisations, transcripts, Rada process, bills.
-- Derived tables (debates, speeches) and analysis tables arrive in later migrations.
-- Times from both sources are Kyiv local time without an offset, so they are stored as `timestamp`.

CREATE EXTENSION IF NOT EXISTS vector;
CREATE EXTENSION IF NOT EXISTS pg_trgm;

-- ── Provenance ──────────────────────────────────────────────────────────────

CREATE TABLE source_snapshots (
    snapshot_id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    source        text        NOT NULL CHECK (source IN ('parlamint', 'rada')),
    version       text        NOT NULL,
    fetched_at    timestamptz NOT NULL,
    manifest      jsonb       NOT NULL,
    UNIQUE (source, version)
);

CREATE TABLE pipeline_runs (
    run_id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    stage            text        NOT NULL,
    pipeline_version text        NOT NULL,
    started_at       timestamptz NOT NULL DEFAULT now(),
    finished_at      timestamptz,
    status           text        NOT NULL DEFAULT 'running' CHECK (status IN ('running', 'succeeded', 'failed')),
    stats            jsonb       NOT NULL DEFAULT '{}'
);

-- ── People and organisations (ParlaMint) ────────────────────────────────────

CREATE TABLE persons (
    person_id   text PRIMARY KEY,               -- ParlaMint xml:id, e.g. ДмитроОлександровичРазумков.1983
    full_name   text NOT NULL,
    surname     text NOT NULL,
    forename    text NOT NULL,
    patronymic  text,
    short_key   text NOT NULL,                  -- Rada.Core.Names.ShortNameKey
    birth_date  date,
    sex         text,
    photo_urls  text[] NOT NULL DEFAULT '{}'
);
CREATE INDEX persons_short_key_idx ON persons (short_key);

CREATE TABLE orgs (
    org_id     text PRIMARY KEY,                -- ParlaMint xml:id, e.g. fr.sn
    kind       text NOT NULL,                   -- politicalParty | parliamentaryGroup | parliament | government | republic
    name       text NOT NULL,
    acronym    text,
    from_date  date,
    to_date    date
);

CREATE TABLE org_relations (
    relation_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    relation    text   NOT NULL,                -- coalition | opposition | renaming | representing
    mutual      text[] NOT NULL DEFAULT '{}',
    active      text,
    passive     text,
    from_date   date,
    to_date     date
);

CREATE TABLE affiliations (
    affiliation_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    person_id      text NOT NULL REFERENCES persons,
    org_id         text NOT NULL REFERENCES orgs,
    role           text NOT NULL,               -- member | representative | minister | head | ...
    from_date      date,
    to_date        date,
    term           text,                        -- @ana, e.g. #ВРУ.9
    UNIQUE NULLS NOT DISTINCT (person_id, org_id, role, from_date)
);
CREATE INDEX affiliations_person_idx ON affiliations (person_id, from_date);

-- ── Deputies (Rada open data) ───────────────────────────────────────────────

CREATE TABLE deputies (
    rada_id      integer PRIMARY KEY,           -- id_mp in roll-call results
    portal_id    integer,                       -- "id" in mps09-data
    full_name    text     NOT NULL,
    short_key    text     NOT NULL,
    birth_date   date,
    photo_id     text,                          -- matches static.rada.gov.ua/dep_img9/<photo_id>.jpg
    convocation  smallint NOT NULL,
    date_begin   date,
    date_end     date
);
CREATE INDEX deputies_photo_idx ON deputies (photo_id);

CREATE TABLE person_links (
    person_id  text    PRIMARY KEY REFERENCES persons,
    rada_id    integer NOT NULL UNIQUE REFERENCES deputies,
    method     text    NOT NULL CHECK (method IN ('photo+name_birth', 'photo', 'name_birth', 'manual'))
);

CREATE TABLE rada_factions (
    code  smallint PRIMARY KEY,                 -- faction code in roll-call results; 0 = позафракційні
    name  text NOT NULL,
    kind  text NOT NULL CHECK (kind IN ('faction', 'group', 'none'))
);

-- ── Transcripts (ParlaMint) ─────────────────────────────────────────────────

CREATE TABLE sittings (
    sitting_id    text PRIMARY KEY,             -- e.g. ParlaMint-UA_2021-07-01-m1
    sitting_date  date     NOT NULL,
    meeting_no    smallint NOT NULL,            -- the -mN suffix
    term          smallint,
    session       smallint,
    source_url    text,                         -- official stenogram on rada.gov.ua
    snapshot_id   bigint REFERENCES source_snapshots
);
CREATE INDEX sittings_date_idx ON sittings (sitting_date);

-- Agenda questions are referenced from utterances, so they come first.
CREATE TABLE agenda_questions (
    question_id  bigint PRIMARY KEY,            -- id_question
    agenda_date  date NOT NULL,
    number       text,                          -- registration number, e.g. 5599-П3; NULL for non-bill items
    init_kind    text,                          -- Д | П | У | Б
    title        text NOT NULL,
    family_key   text
);
CREATE INDEX agenda_questions_family_idx ON agenda_questions (family_key);

CREATE TABLE utterances (
    utterance_id  text PRIMARY KEY,             -- ParlaMint u/@xml:id
    sitting_id    text    NOT NULL REFERENCES sittings,
    ord           integer NOT NULL,             -- position among body elements of the sitting
    person_id     text REFERENCES persons,
    role          text    NOT NULL CHECK (role IN ('chair', 'regular', 'guest')),
    started_at    timestamp,
    time_exact    boolean NOT NULL DEFAULT false,
    question_id   bigint REFERENCES agenda_questions,
    align_method  text CHECK (align_method IN ('direct', 'fill', 'none')),
    UNIQUE (sitting_id, ord)
);
CREATE INDEX utterances_question_idx ON utterances (question_id);
CREATE INDEX utterances_person_idx ON utterances (person_id);

CREATE TABLE segments (
    segment_id    text PRIMARY KEY,             -- ParlaMint seg/@xml:id
    utterance_id  text    NOT NULL REFERENCES utterances,
    ord           integer NOT NULL,
    lang          text    NOT NULL,
    text          text    NOT NULL,             -- exact source text, never rewritten
    tsv           tsvector GENERATED ALWAYS AS (to_tsvector('simple', text)) STORED,
    embedding     vector(1024),                 -- bge-m3; HNSW index is created once embeddings exist
    UNIQUE (utterance_id, ord)
);
CREATE INDEX segments_tsv_idx ON segments USING gin (tsv);

CREATE TABLE stage_notes (
    sitting_id    text    NOT NULL REFERENCES sittings,
    ord           integer NOT NULL,             -- same position counter as utterances.ord
    utterance_id  text REFERENCES utterances,   -- set when the note sits inside an utterance
    kind          text    NOT NULL,             -- narrative | comment | date | vocal | kinesic | incident
    text          text    NOT NULL,
    PRIMARY KEY (sitting_id, ord)
);

-- ── Rada process (open data) ────────────────────────────────────────────────

CREATE TABLE question_reporters (
    question_id  bigint   NOT NULL REFERENCES agenda_questions,
    ord          smallint NOT NULL,
    kind         char(1)  NOT NULL CHECK (kind IN ('D', 'S')),   -- доповідач | співдоповідач
    position     text,
    name         text     NOT NULL,
    rada_id      integer REFERENCES deputies,
    PRIMARY KEY (question_id, ord)
);

CREATE TABLE chron_events (
    question_id    bigint    NOT NULL,          -- not a FK: the chronology may cite questions missing from the agenda dictionary
    ord            integer   NOT NULL,
    at             timestamp NOT NULL,
    kind           text      NOT NULL CHECK (kind IN ('speech', 'vote', 'registration', 'other')),
    name           text      NOT NULL,
    short_key      text,
    vote_event_id  integer,
    PRIMARY KEY (question_id, ord)
);
CREATE INDEX chron_events_at_idx ON chron_events (at);

CREATE TABLE vote_events (
    vote_event_id      integer   PRIMARY KEY,   -- id_event
    question_id        bigint    NOT NULL,
    at                 timestamp NOT NULL,
    title              text      NOT NULL,
    kind               text,                    -- basis | whole | amendment | cancel_resolution | ... (vote-semantics stage)
    polarity           smallint CHECK (polarity IN (-1, 0, 1)),
    stage              text,
    votes_for          integer,
    votes_against      integer,
    abstain            integer,
    not_voting         integer,
    absent             integer,
    presence           integer,
    total              integer,
    adopted            boolean,
    anchor_segment_id  text REFERENCES segments
);
CREATE INDEX vote_events_question_idx ON vote_events (question_id);

CREATE TABLE vote_records (
    vote_event_id  integer  NOT NULL REFERENCES vote_events,
    rada_id        integer  NOT NULL REFERENCES deputies,
    faction_code   smallint NOT NULL,
    choice         smallint NOT NULL CHECK (choice BETWEEN 0 AND 5),  -- 0 absent, 1 for, 2 against, 3 abstain, 4 not voting, 5 present
    PRIMARY KEY (vote_event_id, rada_id)
);
CREATE INDEX vote_records_deputy_idx ON vote_records (rada_id, vote_event_id);

-- ── Bills (Rada open data) ──────────────────────────────────────────────────

CREATE TABLE bills (
    bill_id             integer PRIMARY KEY,
    number              text    NOT NULL,
    family_key          text    NOT NULL,
    role                text CHECK (role IN ('main', 'alternative', 'revised', 'resolution')),
    type                text    NOT NULL,
    title               text    NOT NULL,
    registered_at       date,
    initiator           text,
    rubric              text,
    current_phase       text,
    current_phase_date  date
);
CREATE INDEX bills_number_idx ON bills (number);
CREATE INDEX bills_family_idx ON bills (family_key);
CREATE INDEX bills_title_trgm_idx ON bills USING gin (title gin_trgm_ops);

CREATE TABLE bill_passings (
    bill_id    integer  NOT NULL REFERENCES bills,
    ord        smallint NOT NULL,
    passed_on  date     NOT NULL,
    title      text     NOT NULL,
    PRIMARY KEY (bill_id, ord)
);
