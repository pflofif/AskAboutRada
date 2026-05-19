import datetime
import re
from typing import Dict, List, Any

from asyncpg import Pool

_CYRILLIC_WORD = re.compile(r"[А-ЯІЇЄҐ][а-яіїєґ'\u02BC\-]+")


class SpeakerRepository:
    def __init__(self, pool: Pool):
        self.pool = pool

    async def _fetch_one(self, query: str, *args) -> Dict | None:
        async with self.pool.acquire() as conn:
            row = await conn.fetchrow(query, *args)
            return dict(row) if row else None

    async def get_speaker_with_faction(
        self, speaker_id: str, session_date: datetime.date
    ) -> Dict | None:
        query = """
            SELECT
                s.speaker_id,
                s.full_name,
                s.short_name,
                s.image_url,
                a.org_name AS faction,
                a.role
            FROM speakers s
            LEFT JOIN affiliations a 
                ON a.speaker_id = s.speaker_id
               AND a.from_date <= $2
               AND (a.to_date IS NULL OR a.to_date >= $2)
            WHERE s.speaker_id = $1
            ORDER BY a.from_date DESC NULLS LAST
            LIMIT 1
        """
        return await self._fetch_one(query, speaker_id, session_date)

    async def get_speaker_by_id(self, speaker_id: str) -> Dict | None:
        query = """
            SELECT * FROM speakers 
            WHERE speaker_id = $1
            LIMIT 1
        """
        return await self._fetch_one(query, speaker_id)

    async def search_speaker_by_name_fragment(self, compound_id: str, session_date: datetime.date):
        """
        Fuzzy speaker lookup with two-tier fallback.

        Tier 1 — first+surname: both the first and last Cyrillic word of the
                 compound must appear in the same DB field.
                 'ОленаМошенець' → finds 'ОленаВолодимирівнаМошенець.1983' ✓
                 'РусланОлексійовичСтефанчук' → finds correct Руслан, not Микола ✓

        Tier 2 — surname only: just the last capitalized word.
        """
        words = _CYRILLIC_WORD.findall(compound_id.split(".")[0])
        if not words:
            return None

        first_name = words[0]
        surname = words[-1]

        # Tier 1: both first name AND surname must appear in the same field
        if first_name != surname:
            row = await self._fetch_one(
                """
                SELECT
                    s.speaker_id, s.full_name, s.short_name, s.image_url,
                    a.org_name AS faction, a.role
                FROM speakers s
                LEFT JOIN affiliations a
                    ON a.speaker_id = s.speaker_id
                   AND a.from_date <= $3
                   AND (a.to_date IS NULL OR a.to_date >= $3)
                WHERE (s.speaker_id ILIKE '%' || $1 || '%' AND s.speaker_id ILIKE '%' || $2 || '%')
                   OR (s.full_name  ILIKE '%' || $1 || '%' AND s.full_name  ILIKE '%' || $2 || '%')
                ORDER BY a.from_date DESC NULLS LAST
                LIMIT 1
                """,
                first_name, surname, session_date,
            )
            if row:
                return row

        # Tier 2: surname only
        return await self._fetch_one(
            """
            SELECT
                s.speaker_id, s.full_name, s.short_name, s.image_url,
                a.org_name AS faction, a.role
            FROM speakers s
            LEFT JOIN affiliations a
                ON a.speaker_id = s.speaker_id
               AND a.from_date <= $2
               AND (a.to_date IS NULL OR a.to_date >= $2)
            WHERE s.speaker_id ILIKE '%' || $1 || '%'
               OR s.full_name  ILIKE '%' || $1 || '%'
            ORDER BY a.from_date DESC NULLS LAST
            LIMIT 1
            """,
            surname, session_date,
        )

    async def insert_speaker(self, speaker: Dict) -> None:
        async with self.pool.acquire() as conn:
            await conn.execute(
                """
                INSERT INTO speakers (speaker_id, full_name, short_name, birth_date, image_url)
                VALUES ($1, $2, $3, $4, $5)
                ON CONFLICT (speaker_id) DO NOTHING
                """,
                speaker['speaker_id'],
                speaker['full_name'],
                speaker.get('short_name'),
                speaker.get('birth_date'),
                speaker.get('image_url'),
            )

    async def insert_affiliations(self, affiliations: List[Dict], org_names: Dict[str, str]) -> None:
        if not affiliations:
            return
        async with self.pool.acquire() as conn:
            for aff in affiliations:
                org_name = org_names.get(aff['org_id'])
                await conn.execute(
                    """
                    INSERT INTO affiliations (speaker_id, org_id, org_name, role, from_date, to_date)
                    VALUES ($1, $2, $3, $4, $5, $6)
                    ON CONFLICT (speaker_id, org_id, from_date) DO NOTHING
                    """,
                    aff['speaker_id'],
                    aff['org_id'],
                    org_name,
                    aff['role'],
                    aff['from_date'],
                    aff.get('to_date'),
                )
                
class SegmentRepository:
    def __init__(self, pool: Pool):
        self.pool = pool

    async def search_by_similarity(self, search_vector: str, limit: int = 15) -> List[Dict]:
        async with self.pool.acquire() as conn:
            rows = await conn.fetch(
                """
                SELECT
                    segment_id,
                    file_name,
                    session_date,
                    u_id,
                    speaker_id,
                    text,
                    1 - (embedding <=> $1::vector) AS similarity
                FROM segments
                WHERE embedding IS NOT NULL
                ORDER BY embedding <=> $1::vector
                LIMIT $2
                """,
                search_vector,
                limit,
            )
            return [dict(r) for r in rows]

    async def search_diverse(
        self,
        search_vector: str,
        limit: int = 15,
        max_per_speaker: int = 2,
    ) -> List[Dict]:
        """
        Returns top-N semantically similar segments with speaker diversity.

        Algorithm:
        1. Fetch top-30 by similarity (2x oversampling).
        2. Filter out trivial procedural chairman segments.
        3. Group by speaker_id and cap at max_per_speaker per speaker.
        4. Interleave round-robin across speakers up to `limit`.
        """
        async with self.pool.acquire() as conn:
            rows = await conn.fetch(
                """
                SELECT
                    segment_id,
                    file_name,
                    session_date,
                    u_id,
                    speaker_id,
                    role,
                    text,
                    1 - (embedding <=> $1::vector) AS similarity
                FROM segments
                WHERE embedding IS NOT NULL
                  AND LENGTH(text) > 50
                  AND NOT (
                      role = 'chair'
                      AND (
                          text ILIKE '%слово надається%'
                          OR text ILIKE '%ставиться на голосування%'
                          OR text ILIKE '%переходимо до розгляду%'
                          OR LENGTH(text) < 100
                      )
                  )
                ORDER BY embedding <=> $1::vector
                LIMIT 30
                """,
                search_vector,
            )

        from collections import defaultdict
        by_speaker: dict = defaultdict(list)
        for row in rows:
            by_speaker[row["speaker_id"]].append(dict(row))

        # Round-robin interleave: take up to max_per_speaker from each speaker
        diverse: List[Dict] = []
        speaker_iters = {k: iter(v[:max_per_speaker]) for k, v in by_speaker.items()}

        while len(diverse) < limit and speaker_iters:
            for speaker_id in list(speaker_iters.keys()):
                try:
                    diverse.append(next(speaker_iters[speaker_id]))
                    if len(diverse) >= limit:
                        break
                except StopIteration:
                    del speaker_iters[speaker_id]

        return diverse
        
    async def insert_segments(self, segments: List[Dict]) -> None:
        async with self.pool.acquire() as conn:
            await conn.executemany(
                """
                INSERT INTO segments
                    (segment_id, file_name, session_date, speaker_id, role, text,
                     u_id, prev_segment_ids, next_segment_ids)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
                ON CONFLICT (segment_id) DO NOTHING
                """,
                [
                    (
                        seg['segment_id'],
                        seg['file_name'],
                        seg['session_date'],
                        seg.get('speaker_id'),
                        seg['role'],
                        seg['text'],
                        seg.get('u_id'),
                        seg.get('prev_segment_ids', []),
                        seg.get('next_segment_ids', []),
                    )
                    for seg in segments
                ],
            )

    async def is_file_loaded(self, file_name: str) -> bool:
        async with self.pool.acquire() as conn:
            row = await conn.fetchrow(
                "SELECT id FROM ingestion_log WHERE file_name = $1 AND status = 'success'",
                file_name,
            )
            return row is not None

    async def log_ingestion(
        self,
        file_name: str,
        segments_count: int,
        status: str = 'success',
        error: str | None = None,
    ) -> None:
        async with self.pool.acquire() as conn:
            await conn.execute(
                """
                INSERT INTO ingestion_log (file_name, segments_count, status, error, finished_at)
                VALUES ($1, $2, $3, $4, NOW())
                """,
                file_name,
                segments_count,
                status,
                error,
            )
            
    async def get_unprocessed_batch(self, batch_size: int = 100) -> List[Dict]:
        async with self.pool.acquire() as conn:
            return await conn.fetch(
                """
                SELECT id, text 
                FROM segments 
                WHERE embedding IS NULL 
                  AND is_failed = FALSE
                  AND text IS NOT NULL 
                  AND TRIM(text) != ''
                ORDER BY id ASC 
                LIMIT $1
                """,
                batch_size
            )
            
    async def mark_as_failed(self, segment_id: int):
        async with self.pool.acquire() as conn:
            await conn.execute(
                "UPDATE segments SET is_failed = TRUE WHERE id = $1",
                segment_id
            )
            
    async def update_embeddings(self, updates: List[tuple]) -> None:
        formatted_updates = [(u[0], str(u[1])) for u in updates]
        
        async with self.pool.acquire() as conn:
            await conn.executemany(
                """
                UPDATE segments 
                SET embedding = $2::vector
                WHERE id = $1
                """,
                formatted_updates
            )

    async def get_segment_by_id(self, segment_id: str) -> Dict | None:
        """Fetch a single segment by its natural segment_id key."""
        async with self.pool.acquire() as conn:
            row = await conn.fetchrow(
                """
                SELECT segment_id, file_name, session_date, speaker_id, role,
                       text, prev_segment_ids, next_segment_ids
                FROM segments
                WHERE segment_id = $1
                """,
                segment_id,
            )
            return dict(row) if row else None

    async def get_segments_by_ids(self, segment_ids: List[str]) -> List[Dict]:
        """Fetch multiple segments by their natural segment_id keys, ordered by DB id."""
        if not segment_ids:
            return []
        async with self.pool.acquire() as conn:
            rows = await conn.fetch(
                """
                SELECT segment_id, speaker_id, role, text
                FROM segments
                WHERE segment_id = ANY($1::text[])
                ORDER BY id
                """,
                segment_ids,
            )
            return [dict(r) for r in rows]

    async def search_by_keyword(self, query: str, limit: int = 10) -> List[Dict]:
        """Full-text search with ILIKE fallback for Ukrainian morphology."""
        async with self.pool.acquire() as conn:
            # Try tsvector first
            rows = await conn.fetch(
                """
                SELECT segment_id, file_name, session_date, speaker_id, role, text,
                       ts_rank(to_tsvector('simple', text),
                               plainto_tsquery('simple', $1)) AS similarity
                FROM segments
                WHERE to_tsvector('simple', text) @@ plainto_tsquery('simple', $1)
                ORDER BY similarity DESC
                LIMIT $2
                """,
                query,
                limit,
            )
            if rows:
                return [dict(r) for r in rows]

            # ILIKE fallback: search each whitespace-separated token individually
            tokens = [t for t in query.split() if len(t) > 3]
            if not tokens:
                return []
            conditions = " OR ".join(f"text ILIKE '%' || ${i + 1} || '%'" for i in range(len(tokens)))
            fallback_rows = await conn.fetch(
                f"""
                SELECT segment_id, file_name, session_date, speaker_id, role, text,
                       0.1::float AS similarity
                FROM segments
                WHERE {conditions}
                LIMIT ${ len(tokens) + 1 }
                """,
                *tokens,
                limit,
            )
            return [dict(r) for r in fallback_rows]