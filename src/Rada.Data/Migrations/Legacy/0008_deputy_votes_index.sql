-- A deputy's votes for the API (GET /api/deputies/{id}/votes). One deputy's records are spread over
-- the whole table, one per heap page: reading them took 24 000 random page reads. With the choice
-- in the index the query is an index-only scan (420 ms → 60 ms on full data). The covering index
-- has the same leading columns as the one it replaces, so it serves the foreign key too.
CREATE INDEX vote_records_deputy_choice_idx ON vote_records (rada_id, vote_event_id) INCLUDE (choice);
DROP INDEX vote_records_deputy_idx;
