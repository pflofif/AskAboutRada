-- The analysis of each speech as the pages show it (M3), written by `materialize` with the bill pages, under the
-- configuration the pages show; the API serves it with the full text of the speech. No foreign key to speeches:
-- `debates` rebuilds them, and `materialize` rewrites this table.

CREATE TABLE speech_analysis_pages (
    speech_id  text PRIMARY KEY,
    payload    json NOT NULL
);
