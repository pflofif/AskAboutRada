CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE agenda_questions (
    question_id bigint NOT NULL,
    agenda_date date NOT NULL,
    number text,
    init_kind text,
    title text NOT NULL,
    family_key text,
    CONSTRAINT agenda_questions_pkey PRIMARY KEY (question_id)
);

CREATE TABLE analysis_runs (
    run_id bigint GENERATED ALWAYS AS IDENTITY,
    speech_id text NOT NULL,
    input_hash text NOT NULL,
    text_hash text NOT NULL,
    model text NOT NULL,
    settings jsonb NOT NULL,
    settings_hash text NOT NULL,
    prompt_version text NOT NULL,
    prompt_hash text NOT NULL,
    run_no smallint NOT NULL,
    status text NOT NULL,
    attempts smallint NOT NULL,
    output jsonb,
    raw_output text,
    error text,
    tokens_in integer,
    tokens_out integer,
    latency_ms integer,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT analysis_runs_pkey PRIMARY KEY (run_id),
    CONSTRAINT analysis_runs_input_hash_model_settings_hash_run_no_key UNIQUE (input_hash, model, settings_hash, run_no),
    CONSTRAINT analysis_runs_status_check CHECK (status IN ('ok', 'invalid', 'error'))
);

CREATE TABLE bill_pages (
    family_key text NOT NULL,
    title text NOT NULL,
    numbers text[] NOT NULL,
    last_date date NOT NULL,
    debates integer NOT NULL,
    speeches integer NOT NULL,
    pipeline_version text NOT NULL,
    built_at timestamp with time zone NOT NULL,
    payload json NOT NULL,
    CONSTRAINT bill_pages_pkey PRIMARY KEY (family_key)
);

CREATE TABLE bills (
    bill_id integer NOT NULL,
    number text NOT NULL,
    family_key text NOT NULL,
    role text,
    type text NOT NULL,
    title text NOT NULL,
    registered_at date,
    initiator text,
    rubric text,
    current_phase text,
    current_phase_date date,
    source_url text,
    CONSTRAINT bills_pkey PRIMARY KEY (bill_id),
    CONSTRAINT bills_role_check CHECK (role IN ('main', 'alternative', 'revised', 'resolution'))
);

CREATE TABLE chron_events (
    event_date date NOT NULL,
    ord integer NOT NULL,
    question_id bigint NOT NULL,
    at timestamp without time zone NOT NULL,
    kind text NOT NULL,
    name text NOT NULL,
    short_key text,
    vote_event_id integer,
    CONSTRAINT chron_events_pkey PRIMARY KEY (event_date, ord),
    CONSTRAINT chron_events_kind_check CHECK (kind IN ('speech', 'vote', 'registration', 'open_vote', 'other'))
);

CREATE TABLE deputies (
    rada_id integer NOT NULL,
    portal_id integer,
    full_name text NOT NULL,
    short_key text NOT NULL,
    birth_date date,
    photo_id text,
    convocation smallint NOT NULL,
    date_begin date,
    date_end date,
    profile_url text,
    CONSTRAINT deputies_pkey PRIMARY KEY (rada_id)
);

CREATE TABLE ingested_files (
    source text NOT NULL,
    path text NOT NULL,
    sha256 text NOT NULL,
    ingested_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT ingested_files_pkey PRIMARY KEY (source, path)
);

CREATE TABLE org_relations (
    relation_id bigint GENERATED ALWAYS AS IDENTITY,
    relation text NOT NULL,
    mutual text[] NOT NULL DEFAULT ('{}'::text[]),
    active text,
    passive text,
    from_date date,
    to_date date,
    term text,
    CONSTRAINT org_relations_pkey PRIMARY KEY (relation_id)
);

CREATE TABLE orgs (
    org_id text NOT NULL,
    kind text NOT NULL,
    name text NOT NULL,
    acronym text,
    from_date date,
    to_date date,
    CONSTRAINT orgs_pkey PRIMARY KEY (org_id)
);

CREATE TABLE persons (
    person_id text NOT NULL,
    full_name text NOT NULL,
    surname text NOT NULL,
    forename text NOT NULL,
    patronymic text,
    short_key text NOT NULL,
    birth_date date,
    sex text,
    photo_urls text[] NOT NULL DEFAULT ('{}'::text[]),
    birth_year smallint,
    CONSTRAINT persons_pkey PRIMARY KEY (person_id)
);

CREATE TABLE pipeline_runs (
    run_id bigint GENERATED ALWAYS AS IDENTITY,
    stage text NOT NULL,
    pipeline_version text NOT NULL,
    started_at timestamp with time zone NOT NULL DEFAULT (now()),
    finished_at timestamp with time zone,
    status text NOT NULL DEFAULT ('running'),
    stats jsonb NOT NULL DEFAULT ('{}'),
    CONSTRAINT pipeline_runs_pkey PRIMARY KEY (run_id),
    CONSTRAINT pipeline_runs_status_check CHECK (status IN ('running', 'succeeded', 'failed'))
);

CREATE TABLE rada_factions (
    code smallint NOT NULL,
    name text NOT NULL,
    kind text NOT NULL,
    CONSTRAINT rada_factions_pkey PRIMARY KEY (code),
    CONSTRAINT rada_factions_kind_check CHECK (kind IN ('faction', 'group', 'none'))
);

CREATE TABLE source_snapshots (
    snapshot_id bigint GENERATED ALWAYS AS IDENTITY,
    source text NOT NULL,
    version text NOT NULL,
    fetched_at timestamp with time zone NOT NULL,
    manifest jsonb NOT NULL,
    CONSTRAINT source_snapshots_pkey PRIMARY KEY (snapshot_id),
    CONSTRAINT source_snapshots_source_version_key UNIQUE (source, version),
    CONSTRAINT source_snapshots_source_check CHECK (source IN ('parlamint', 'rada'))
);

CREATE TABLE speech_analysis_pages (
    speech_id text NOT NULL,
    payload json NOT NULL,
    CONSTRAINT speech_analysis_pages_pkey PRIMARY KEY (speech_id)
);

CREATE TABLE debates (
    question_id bigint NOT NULL,
    debate_date date NOT NULL,
    family_key text,
    number text,
    stage text NOT NULL,
    CONSTRAINT debates_pkey PRIMARY KEY (question_id, debate_date),
    CONSTRAINT debates_question_id_fkey FOREIGN KEY (question_id) REFERENCES agenda_questions (question_id)
);

CREATE TABLE arguments (
    run_id bigint NOT NULL,
    ord smallint NOT NULL,
    speech_id text NOT NULL,
    claim text NOT NULL,
    polarity text NOT NULL,
    paragraph text NOT NULL,
    quote_model text NOT NULL,
    segment_id text,
    quote text,
    char_start integer,
    char_end integer,
    verification text NOT NULL,
    reason text,
    note text,
    similarity real,
    CONSTRAINT arguments_pkey PRIMARY KEY (run_id, ord),
    CONSTRAINT arguments_polarity_check CHECK (polarity IN ('pro', 'con', 'neutral')),
    CONSTRAINT arguments_verification_check CHECK (verification IN ('exact', 'snapped', 'rejected')),
    CONSTRAINT arguments_run_id_fkey FOREIGN KEY (run_id) REFERENCES analysis_runs (run_id) ON DELETE CASCADE
);

CREATE TABLE stances (
    speech_id text NOT NULL,
    model text NOT NULL,
    prompt_hash text NOT NULL,
    settings_hash text NOT NULL,
    input_hash text NOT NULL,
    label text NOT NULL,
    target text NOT NULL,
    agreement_runs smallint NOT NULL,
    total_runs smallint NOT NULL,
    rationale text NOT NULL,
    run_id bigint NOT NULL,
    CONSTRAINT stances_pkey PRIMARY KEY (speech_id, model, prompt_hash, settings_hash),
    CONSTRAINT stances_label_check CHECK (label IN ('pro', 'con', 'conditional', 'neutral', 'unclear')),
    CONSTRAINT stances_target_check CHECK (target IN ('bill', 'procedure', 'other_bill')),
    CONSTRAINT stances_run_id_fkey FOREIGN KEY (run_id) REFERENCES analysis_runs (run_id) ON DELETE CASCADE
);

CREATE TABLE bill_passings (
    bill_id integer NOT NULL,
    ord smallint NOT NULL,
    passed_on date NOT NULL,
    title text NOT NULL,
    CONSTRAINT bill_passings_pkey PRIMARY KEY (bill_id, ord),
    CONSTRAINT bill_passings_bill_id_fkey FOREIGN KEY (bill_id) REFERENCES bills (bill_id)
);

CREATE TABLE question_reporters (
    question_id bigint NOT NULL,
    ord smallint NOT NULL,
    kind character(1) NOT NULL,
    position text,
    name text NOT NULL,
    rada_id integer,
    CONSTRAINT question_reporters_pkey PRIMARY KEY (question_id, ord),
    CONSTRAINT question_reporters_kind_check CHECK (kind IN ('D', 'S')),
    CONSTRAINT question_reporters_question_id_fkey FOREIGN KEY (question_id) REFERENCES agenda_questions (question_id),
    CONSTRAINT question_reporters_rada_id_fkey FOREIGN KEY (rada_id) REFERENCES deputies (rada_id)
);

CREATE TABLE affiliations (
    affiliation_id bigint GENERATED ALWAYS AS IDENTITY,
    person_id text NOT NULL,
    org_id text NOT NULL,
    role text NOT NULL,
    from_date date,
    to_date date,
    term text,
    CONSTRAINT affiliations_pkey PRIMARY KEY (affiliation_id),
    CONSTRAINT affiliations_org_id_fkey FOREIGN KEY (org_id) REFERENCES orgs (org_id),
    CONSTRAINT affiliations_person_id_fkey FOREIGN KEY (person_id) REFERENCES persons (person_id)
);

CREATE TABLE deputy_pages (
    rada_id integer NOT NULL,
    rada_ids integer[] NOT NULL,
    person_id text,
    full_name text NOT NULL,
    names text NOT NULL,
    speeches integer NOT NULL,
    pipeline_version text NOT NULL,
    built_at timestamp with time zone NOT NULL,
    payload json NOT NULL,
    CONSTRAINT deputy_pages_pkey PRIMARY KEY (rada_id),
    CONSTRAINT deputy_pages_person_id_fkey FOREIGN KEY (person_id) REFERENCES persons (person_id),
    CONSTRAINT deputy_pages_rada_id_fkey FOREIGN KEY (rada_id) REFERENCES deputies (rada_id)
);

CREATE TABLE person_links (
    person_id text NOT NULL,
    rada_id integer NOT NULL,
    method text NOT NULL,
    CONSTRAINT person_links_pkey PRIMARY KEY (person_id, rada_id),
    CONSTRAINT person_links_rada_id_key UNIQUE (rada_id),
    CONSTRAINT person_links_method_check CHECK (method IN ('photo+name_birth', 'photo', 'name_birth', 'manual')),
    CONSTRAINT person_links_person_id_fkey FOREIGN KEY (person_id) REFERENCES persons (person_id),
    CONSTRAINT person_links_rada_id_fkey FOREIGN KEY (rada_id) REFERENCES deputies (rada_id)
);

CREATE TABLE person_names (
    person_id text NOT NULL,
    ord smallint NOT NULL,
    surname text NOT NULL,
    forename text NOT NULL,
    patronymic text,
    short_key text NOT NULL,
    from_date date,
    to_date date,
    CONSTRAINT person_names_pkey PRIMARY KEY (person_id, ord),
    CONSTRAINT person_names_person_id_fkey FOREIGN KEY (person_id) REFERENCES persons (person_id) ON DELETE CASCADE
);

CREATE TABLE faction_memberships (
    rada_id integer NOT NULL,
    from_at timestamp without time zone NOT NULL,
    to_at timestamp without time zone,
    faction_code smallint NOT NULL,
    CONSTRAINT faction_memberships_pkey PRIMARY KEY (rada_id, from_at),
    CONSTRAINT faction_memberships_faction_code_fkey FOREIGN KEY (faction_code) REFERENCES rada_factions (code),
    CONSTRAINT faction_memberships_rada_id_fkey FOREIGN KEY (rada_id) REFERENCES deputies (rada_id)
);

CREATE TABLE sittings (
    sitting_id text NOT NULL,
    sitting_date date NOT NULL,
    meeting_no smallint NOT NULL,
    term smallint,
    session smallint,
    source_url text,
    snapshot_id bigint,
    CONSTRAINT sittings_pkey PRIMARY KEY (sitting_id),
    CONSTRAINT sittings_snapshot_id_fkey FOREIGN KEY (snapshot_id) REFERENCES source_snapshots (snapshot_id)
);

CREATE TABLE speeches (
    speech_id text NOT NULL,
    question_id bigint NOT NULL,
    debate_date date NOT NULL,
    person_id text NOT NULL,
    ord integer NOT NULL,
    speech_type text NOT NULL,
    amendment_no integer NOT NULL DEFAULT (0),
    utterance_ids text[] NOT NULL,
    segment_ids text[] NOT NULL,
    words integer NOT NULL,
    text_hash text NOT NULL,
    CONSTRAINT speeches_pkey PRIMARY KEY (speech_id),
    CONSTRAINT speeches_person_id_fkey FOREIGN KEY (person_id) REFERENCES persons (person_id),
    CONSTRAINT speeches_question_id_debate_date_fkey FOREIGN KEY (question_id, debate_date) REFERENCES debates (question_id, debate_date) ON DELETE CASCADE
);

CREATE TABLE utterances (
    utterance_id text NOT NULL,
    sitting_id text NOT NULL,
    ord integer NOT NULL,
    person_id text,
    role text NOT NULL,
    started_at timestamp without time zone,
    time_exact boolean NOT NULL DEFAULT FALSE,
    question_id bigint,
    align_method text,
    CONSTRAINT utterances_pkey PRIMARY KEY (utterance_id),
    CONSTRAINT utterances_sitting_id_ord_key UNIQUE (sitting_id, ord),
    CONSTRAINT utterances_align_method_check CHECK (align_method IN ('direct', 'fill', 'none')),
    CONSTRAINT utterances_role_check CHECK (role IN ('chair', 'regular', 'guest')),
    CONSTRAINT utterances_person_id_fkey FOREIGN KEY (person_id) REFERENCES persons (person_id),
    CONSTRAINT utterances_question_id_fkey FOREIGN KEY (question_id) REFERENCES agenda_questions (question_id),
    CONSTRAINT utterances_sitting_id_fkey FOREIGN KEY (sitting_id) REFERENCES sittings (sitting_id)
);

CREATE TABLE segments (
    segment_id text NOT NULL,
    utterance_id text NOT NULL,
    ord integer NOT NULL,
    lang text NOT NULL,
    text text NOT NULL,
    tsv tsvector GENERATED ALWAYS AS (to_tsvector('simple', text)) STORED,
    embedding vector(1024),
    started_at timestamp without time zone,
    CONSTRAINT segments_pkey PRIMARY KEY (segment_id),
    CONSTRAINT segments_utterance_id_ord_key UNIQUE (utterance_id, ord),
    CONSTRAINT segments_utterance_id_fkey FOREIGN KEY (utterance_id) REFERENCES utterances (utterance_id)
);

CREATE TABLE stage_notes (
    sitting_id text NOT NULL,
    ord integer NOT NULL,
    utterance_id text,
    kind text NOT NULL,
    text text NOT NULL,
    segment_id text,
    CONSTRAINT stage_notes_pkey PRIMARY KEY (sitting_id, ord),
    CONSTRAINT stage_notes_segment_id_fkey FOREIGN KEY (segment_id) REFERENCES segments (segment_id) ON DELETE CASCADE,
    CONSTRAINT stage_notes_sitting_id_fkey FOREIGN KEY (sitting_id) REFERENCES sittings (sitting_id),
    CONSTRAINT stage_notes_utterance_id_fkey FOREIGN KEY (utterance_id) REFERENCES utterances (utterance_id)
);

CREATE TABLE vote_events (
    vote_event_id integer NOT NULL,
    question_id bigint NOT NULL,
    at timestamp without time zone NOT NULL,
    title text NOT NULL,
    kind text,
    polarity smallint,
    stage text,
    votes_for integer,
    votes_against integer,
    abstain integer,
    not_voting integer,
    absent integer,
    presence integer,
    total integer,
    adopted boolean,
    anchor_segment_id text,
    amendment_no integer,
    target_number text,
    rule_id text,
    CONSTRAINT vote_events_pkey PRIMARY KEY (vote_event_id),
    CONSTRAINT vote_events_polarity_check CHECK (polarity IN (-1, 0, 1)),
    CONSTRAINT vote_events_anchor_segment_id_fkey FOREIGN KEY (anchor_segment_id) REFERENCES segments (segment_id) ON DELETE SET NULL
);

CREATE TABLE vote_faction_tallies (
    vote_event_id integer NOT NULL,
    faction_code smallint,
    votes_for integer NOT NULL,
    votes_against integer NOT NULL,
    abstain integer NOT NULL,
    not_voting integer NOT NULL,
    absent integer NOT NULL,
    CONSTRAINT vote_faction_tallies_faction_code_fkey FOREIGN KEY (faction_code) REFERENCES rada_factions (code),
    CONSTRAINT vote_faction_tallies_vote_event_id_fkey FOREIGN KEY (vote_event_id) REFERENCES vote_events (vote_event_id) ON DELETE CASCADE
);

CREATE TABLE vote_records (
    vote_event_id integer NOT NULL,
    rada_id integer NOT NULL,
    faction_code smallint NOT NULL,
    choice smallint NOT NULL,
    CONSTRAINT vote_records_pkey PRIMARY KEY (vote_event_id, rada_id),
    CONSTRAINT vote_records_choice_check CHECK (choice BETWEEN 0 AND 5),
    CONSTRAINT vote_records_rada_id_fkey FOREIGN KEY (rada_id) REFERENCES deputies (rada_id),
    CONSTRAINT vote_records_vote_event_id_fkey FOREIGN KEY (vote_event_id) REFERENCES vote_events (vote_event_id)
);

ALTER TABLE affiliations ADD CONSTRAINT affiliations_person_id_org_id_role_from_date_key
    UNIQUE NULLS NOT DISTINCT (person_id, org_id, role, from_date);

CREATE INDEX affiliations_person_idx ON affiliations (person_id, from_date);

CREATE INDEX agenda_questions_family_idx ON agenda_questions (family_key);

CREATE INDEX analysis_runs_configuration_idx ON analysis_runs (model, prompt_hash, settings_hash);

CREATE INDEX analysis_runs_speech_idx ON analysis_runs (speech_id);

CREATE INDEX arguments_segment_idx ON arguments (segment_id);

CREATE INDEX arguments_speech_idx ON arguments (speech_id);

CREATE INDEX bill_pages_numbers_idx ON bill_pages USING gin (numbers);

CREATE INDEX bill_pages_title_trgm_idx ON bill_pages USING gin (title gin_trgm_ops);

CREATE INDEX bills_family_idx ON bills (family_key);

CREATE INDEX bills_number_idx ON bills (number);

CREATE INDEX bills_title_trgm_idx ON bills USING gin (title gin_trgm_ops);

CREATE INDEX chron_events_question_idx ON chron_events (question_id);

CREATE INDEX chron_events_vote_idx ON chron_events (vote_event_id);

CREATE INDEX debates_family_idx ON debates (family_key);

CREATE INDEX deputies_photo_idx ON deputies (photo_id);

CREATE INDEX deputy_pages_names_trgm_idx ON deputy_pages USING gin (names gin_trgm_ops);

CREATE INDEX deputy_pages_person_idx ON deputy_pages (person_id);

CREATE INDEX deputy_pages_rada_ids_idx ON deputy_pages USING gin (rada_ids);

CREATE INDEX faction_memberships_faction_idx ON faction_memberships (faction_code);

CREATE INDEX person_names_short_key_idx ON person_names (short_key);

CREATE INDEX persons_short_key_idx ON persons (short_key);

CREATE INDEX segments_tsv_idx ON segments USING gin (tsv);

CREATE INDEX sittings_date_idx ON sittings (sitting_date);

CREATE INDEX speeches_debate_idx ON speeches (question_id, debate_date);

CREATE INDEX speeches_person_idx ON speeches (person_id);

CREATE INDEX stage_notes_segment_idx ON stage_notes (segment_id);

CREATE INDEX stage_notes_utterance_idx ON stage_notes (utterance_id);

CREATE INDEX stances_run_idx ON stances (run_id);

CREATE INDEX utterances_person_idx ON utterances (person_id);

CREATE INDEX utterances_question_idx ON utterances (question_id);

CREATE INDEX vote_events_anchor_idx ON vote_events (anchor_segment_id);

CREATE INDEX vote_events_question_idx ON vote_events (question_id);

CREATE INDEX vote_faction_tallies_faction_idx ON vote_faction_tallies (faction_code);

ALTER TABLE vote_faction_tallies ADD CONSTRAINT vote_faction_tallies_vote_event_id_faction_code_key
    UNIQUE NULLS NOT DISTINCT (vote_event_id, faction_code);

CREATE INDEX vote_records_deputy_choice_idx ON vote_records (rada_id, vote_event_id) INCLUDE (choice);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261207132408_Baseline', '10.0.15');

COMMIT;

