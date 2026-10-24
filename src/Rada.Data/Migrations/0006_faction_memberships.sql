-- Official faction membership with exact times, from the deputies' transition statements
-- (mps-trans_fr.csv). The portal regenerated the chronology files in 2024–2026 with the membership
-- of that moment, so vote_records.faction_code is not the faction at the time of the vote: before
-- 2023-11 it differs from this table for 13.5 % of deputy-days. Filled by ingest-rada.

CREATE TABLE faction_memberships (
    rada_id       integer   NOT NULL REFERENCES deputies,
    from_at       timestamp NOT NULL,           -- Kyiv local time, inclusive
    to_at         timestamp,                    -- exclusive; NULL while it lasts (also after the mandate ends)
    faction_code  smallint  NOT NULL REFERENCES rada_factions,
    PRIMARY KEY (rada_id, from_at)
);
CREATE INDEX faction_memberships_faction_idx ON faction_memberships (faction_code);
