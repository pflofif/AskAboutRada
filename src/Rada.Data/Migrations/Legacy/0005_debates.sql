-- Debates (agenda question × day), speeches (person × debate × amendment) and the meaning of votes.
-- Built by the `debates` stage from aligned utterances; rebuilt per day, keys are stable.

ALTER TABLE vote_events
    ADD COLUMN amendment_no  integer,
    ADD COLUMN target_number text,               -- the bill a "for" vote is about; for cancel resolutions, the family's main bill
    ADD COLUMN rule_id       text;               -- Rada.Core.Votes.VoteSemantics rule that classified the vote

CREATE TABLE debates (
    question_id  bigint NOT NULL REFERENCES agenda_questions,
    debate_date  date   NOT NULL,
    family_key   text,
    number       text,
    stage        text   NOT NULL,                -- R1 | R1W | R2 | CANCEL | REJECT | REPEAT | ADOPTION | OTHER
    PRIMARY KEY (question_id, debate_date)
);
CREATE INDEX debates_family_idx ON debates (family_key);

CREATE TABLE speeches (
    speech_id      text    PRIMARY KEY,          -- question:yyyymmdd:person:amendment
    question_id    bigint  NOT NULL,
    debate_date    date    NOT NULL,
    person_id      text    NOT NULL REFERENCES persons,
    ord            integer NOT NULL,             -- position of the first paragraph in the day
    speech_type    text    NOT NULL,             -- report | co_report | amendment | vote_motive | faction_statement | procedural | discussion
    amendment_no   integer NOT NULL DEFAULT 0,
    utterance_ids  text[]  NOT NULL,
    segment_ids    text[]  NOT NULL,
    words          integer NOT NULL,
    text_hash      text    NOT NULL,             -- SHA-256 of the speech text: the analysis cache key
    FOREIGN KEY (question_id, debate_date) REFERENCES debates ON DELETE CASCADE
);
CREATE INDEX speeches_debate_idx ON speeches (question_id, debate_date);
CREATE INDEX speeches_person_idx ON speeches (person_id);
