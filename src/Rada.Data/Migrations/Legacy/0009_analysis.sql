-- Speech analysis by a language model (M3, docs/plans/m3-speech-analysis.md §8–9): every call of the model,
-- the stance of each speech and the arguments with verified quotes.
-- No foreign keys to speeches or segments: `debates` rebuilds speeches day by day, and a cascade would delete
-- analyses that took hours of GPU. A run belongs to its input (input_hash): a rebuilt speech that renders the
-- same input gets the same runs back.

CREATE TABLE analysis_runs (
    run_id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    speech_id       text        NOT NULL,       -- the speech the run was made for; a speech with the same input shares it
    input_hash      text        NOT NULL,       -- SHA-256 of the rendered input: prompt, subject, masked paragraphs, schema
    text_hash       text        NOT NULL,       -- speeches.text_hash at the time of the run
    model           text        NOT NULL,       -- provider:model, e.g. ollama:qwen3:8b
    settings        jsonb       NOT NULL,       -- temperature, thinking, context size
    settings_hash   text        NOT NULL,
    prompt_version  text        NOT NULL,
    prompt_hash     text        NOT NULL,
    run_no          smallint    NOT NULL,
    status          text        NOT NULL CHECK (status IN ('ok', 'invalid', 'error')),
    attempts        smallint    NOT NULL,       -- 2 after a repair
    output          jsonb,                      -- the parsed output; null unless ok
    raw_output      text,                       -- as returned, kept when it is invalid
    error           text,
    tokens_in       integer,
    tokens_out      integer,
    latency_ms      integer,
    created_at      timestamptz NOT NULL DEFAULT now(),
    UNIQUE (input_hash, model, settings_hash, run_no)
);
CREATE INDEX analysis_runs_speech_idx ON analysis_runs (speech_id);
CREATE INDEX analysis_runs_configuration_idx ON analysis_runs (model, prompt_hash, settings_hash);

-- One row per speech and configuration (model, prompt, settings), rebuilt by verify-quotes from the runs.
CREATE TABLE stances (
    speech_id       text     NOT NULL,
    model           text     NOT NULL,
    prompt_hash     text     NOT NULL,
    settings_hash   text     NOT NULL,
    input_hash      text     NOT NULL,
    label           text     NOT NULL CHECK (label IN ('pro', 'con', 'conditional', 'neutral', 'unclear')),
    target          text     NOT NULL CHECK (target IN ('bill', 'procedure', 'other_bill')),
    agreement_runs  smallint NOT NULL,
    total_runs      smallint NOT NULL,
    rationale       text     NOT NULL,          -- of the representative run
    run_id          bigint   NOT NULL REFERENCES analysis_runs ON DELETE CASCADE,  -- the representative run
    PRIMARY KEY (speech_id, model, prompt_hash, settings_hash)
);
CREATE INDEX stances_run_idx ON stances (run_id);

-- The arguments of every successful run, with the quote checked against segments.text.
CREATE TABLE arguments (
    run_id          bigint   NOT NULL REFERENCES analysis_runs ON DELETE CASCADE,
    ord             smallint NOT NULL,
    speech_id       text     NOT NULL,
    claim           text     NOT NULL,
    polarity        text     NOT NULL CHECK (polarity IN ('pro', 'con', 'neutral')),
    paragraph       text     NOT NULL,          -- as the model cited it: p1, p2, …
    quote_model     text     NOT NULL,          -- what the model wrote
    segment_id      text,                       -- where the quote was found; null when rejected
    quote           text,                       -- the verbatim span of segments.text (exact or snapped)
    char_start      integer,
    char_end        integer,
    verification    text     NOT NULL CHECK (verification IN ('exact', 'snapped', 'rejected')),
    reason          text,                       -- not_found | too_short | too_long | empty | ellipsis | no_paragraph
    note            text,                       -- trimmed | relocated | relocated,trimmed
    similarity      real,
    PRIMARY KEY (run_id, ord)
);
CREATE INDEX arguments_speech_idx ON arguments (speech_id);
CREATE INDEX arguments_segment_idx ON arguments (segment_id);
