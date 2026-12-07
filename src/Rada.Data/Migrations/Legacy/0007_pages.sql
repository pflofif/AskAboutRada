-- Pages for the web demo (M2), built by `materialize`, and the links they show.

-- Official links as the registers give them, not composed from ids. Filled by ingest-rada
-- (rerun it with --force for existing data).
ALTER TABLE bills ADD COLUMN source_url text;          -- bills_main "url": the bill's card
ALTER TABLE deputies ADD COLUMN profile_url text;      -- mps09-data "anketa_url": the deputy's page

-- How each faction voted, by faction at the time of the vote (faction_memberships), not by the
-- faction code in the roll-call results. Registrations are not votes and are left out.
CREATE TABLE vote_faction_tallies (
    vote_event_id  integer  NOT NULL REFERENCES vote_events ON DELETE CASCADE,
    faction_code   smallint REFERENCES rada_factions,  -- NULL: members no membership covers at the time
    votes_for      integer  NOT NULL,
    votes_against  integer  NOT NULL,
    abstain        integer  NOT NULL,
    not_voting     integer  NOT NULL,
    absent         integer  NOT NULL,
    UNIQUE NULLS NOT DISTINCT (vote_event_id, faction_code)
);
CREATE INDEX vote_faction_tallies_faction_idx ON vote_faction_tallies (faction_code);

-- Pages are documents served as they are: `json` keeps the text and its key order and is not
-- re-serialised on every read, and nothing queries inside them.
CREATE TABLE bill_pages (
    family_key        text        PRIMARY KEY,
    title             text        NOT NULL,
    numbers           text[]      NOT NULL,        -- every member and debated number, for lookup by number
    last_date         date        NOT NULL,        -- the latest debate
    debates           integer     NOT NULL,
    speeches          integer     NOT NULL,
    pipeline_version  text        NOT NULL,
    built_at          timestamptz NOT NULL,
    payload           json        NOT NULL
);
CREATE INDEX bill_pages_numbers_idx ON bill_pages USING gin (numbers);
CREATE INDEX bill_pages_title_trgm_idx ON bill_pages USING gin (title gin_trgm_ops);

CREATE TABLE deputy_pages (
    rada_id           integer     PRIMARY KEY REFERENCES deputies,  -- the newest roll-call id of the person
    rada_ids          integer[]   NOT NULL,        -- two after a change of surname
    person_id         text        REFERENCES persons,
    full_name         text        NOT NULL,
    names             text        NOT NULL,        -- every name the person carried, for search
    speeches          integer     NOT NULL,
    pipeline_version  text        NOT NULL,
    built_at          timestamptz NOT NULL,
    payload           json        NOT NULL
);
CREATE INDEX deputy_pages_rada_ids_idx ON deputy_pages USING gin (rada_ids);
CREATE INDEX deputy_pages_person_idx ON deputy_pages (person_id);
CREATE INDEX deputy_pages_names_trgm_idx ON deputy_pages USING gin (names gin_trgm_ops);
