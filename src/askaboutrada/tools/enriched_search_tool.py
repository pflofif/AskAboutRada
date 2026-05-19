"""
EnrichedSearchTool — single tool replacing three tools + metadata_integrator agent.

Pipeline (all pure Python, minimal LLM):
  0. HyDE query expansion  — rewrite user query as a hypothetical parliamentary
     passage so the embedding better matches actual speech segments.
     Embeddings of original + HyDE are averaged and L2-normalised.
  1. Diversity-aware semantic search (search_diverse)
     → keyword fallback if max similarity < threshold
  2. Batch chronological context  (prev/next segments per hit)
  3. Batch speaker metadata       (deduplication + fuzzy lookup)
  4. Merge and return fully enriched segment list
"""
import asyncio
import datetime
import hashlib
import json
import math
from typing import Type

from crewai.tools import BaseTool
from openai import AsyncOpenAI
from pydantic import BaseModel, Field

from application.services.embedding_service import EmbeddingService
from config.settings import settings
from infrastructure.database import get_db_pool, get_redis
from infrastructure.etl.repository import SegmentRepository, SpeakerRepository

_SIMILARITY_THRESHOLD = 0.50

_HYDE_PROMPT = (
    "Напиши 2-3 речення, які міг би виголосити депутат Верховної Ради "
    "під час дебатів на тему: «{query}». "
    "Відповідай ТІЛЬКИ текстом промови українською, без будь-яких пояснень."
)


def _l2_norm(v: list[float]) -> list[float]:
    """L2-normalise a vector in place, return it."""
    mag = math.sqrt(sum(x * x for x in v))
    if mag == 0:
        return v
    return [x / mag for x in v]


def _avg_vectors(a: list[float], b: list[float]) -> list[float]:
    """Element-wise average of two same-length vectors, then L2-normalise."""
    avg = [(x + y) / 2.0 for x, y in zip(a, b)]
    return _l2_norm(avg)


async def _hyde_expand(query: str) -> str:
    """
    Generate a hypothetical parliamentary speech passage via a cheap LLM call.
    Falls back to the original query on any error.
    """
    try:
        client = AsyncOpenAI(base_url=settings.api_base)
        resp = await client.chat.completions.create(
            model=settings.model,
            messages=[{"role": "user", "content": _HYDE_PROMPT.format(query=query)}],
            temperature=0.1,
            max_tokens=150,
        )
        text = resp.choices[0].message.content.strip()
        return text if text else query
    except Exception:
        return query


def _serialize(row: dict) -> dict:
    result = {}
    for k, v in row.items():
        if isinstance(v, (datetime.date, datetime.datetime)):
            result[k] = v.isoformat()
        elif isinstance(v, list):
            result[k] = [str(i) for i in v]
        else:
            result[k] = v
    return result


class EnrichedSearchToolInput(BaseModel):
    query: str = Field(..., description="The search query to find relevant parliamentary segments.")


class EnrichedSearchTool(BaseTool):
    name: str = "Enriched Parliamentary Search Tool"
    description: str = (
        "Performs a complete search pipeline in one call:\n"
        "1. Diversity-aware semantic search over parliamentary segments\n"
        "   (falls back to keyword search when similarity is low)\n"
        "2. Chronological context retrieval (2 prev + 2 next segments per hit)\n"
        "3. Speaker metadata lookup (name, faction, role, image_url)\n\n"
        "Returns a 'results' list where each item already contains:\n"
        "  segment_id, text, similarity, session_date, source_file,\n"
        "  prev_segments, next_segments, speaker_id, speaker_metadata\n\n"
        "Call this tool ONCE with the user query. No further tool calls are needed."
    )
    args_schema: Type[BaseModel] = EnrichedSearchToolInput

    # ------------------------------------------------------------------
    # Main entry
    # ------------------------------------------------------------------

    async def _arun(self, query: str) -> dict:
        cache_key = "enriched:" + hashlib.sha256(query.encode()).hexdigest()
        try:
            redis = await get_redis()
            cached = await redis.get(cache_key)
            if cached:
                return json.loads(cached)
        except Exception:
            pass

        embedding_service = EmbeddingService(
            base_url=settings.ollama_base_url,
            model_name=settings.embed_model_name,
            request_timeout=settings.embed_request_timeout,
        )
        pool = await get_db_pool()
        seg_repo = SegmentRepository(pool)
        spk_repo = SpeakerRepository(pool)

        # ── Step 1: semantic search (HyDE + averaged embedding) ─────
        # Run HyDE expansion and both embeddings concurrently.
        hyde_passage, raw_embedding = await asyncio.gather(
            _hyde_expand(query),
            embedding_service.embed_query(query),
        )
        if hyde_passage != query:
            hyde_embedding = await embedding_service.embed_query(hyde_passage)
            query_embedding = _avg_vectors(raw_embedding, hyde_embedding)
        else:
            query_embedding = _l2_norm(raw_embedding)
        segments = await seg_repo.search_diverse(str(query_embedding))
        segments = [_serialize(s) for s in segments]

        max_sim = max((s.get("similarity") or 0 for s in segments), default=0)
        is_fallback = not segments or max_sim < _SIMILARITY_THRESHOLD
        if is_fallback:
            segments = [_serialize(s) for s in await seg_repo.search_by_keyword(query)]

        # ── Step 2: batch chronological context ──────────────────────
        context_map: dict[str, dict] = {}
        for seg_id in [s["segment_id"] for s in segments]:
            seg = await seg_repo.get_segment_by_id(seg_id)
            if seg:
                prev = await seg_repo.get_segments_by_ids(seg.get("prev_segment_ids") or [])
                nxt  = await seg_repo.get_segments_by_ids(seg.get("next_segment_ids") or [])
                context_map[seg_id] = {
                    "prev_segments": [_serialize(s) for s in prev],
                    "next_segments": [_serialize(s) for s in nxt],
                }

        # ── Step 3: batch metadata (Python deduplication, no LLM) ───
        seen: dict[str, str] = {}        # speaker_id → latest session_date
        for s in segments:
            sid   = s.get("speaker_id") or ""
            sdate = s.get("session_date") or ""
            if sid and (sid not in seen or sdate > seen[sid]):
                seen[sid] = sdate

        metadata_map: dict[str, dict] = {}
        for speaker_id, session_date_str in seen.items():
            clean = speaker_id.lstrip("#")
            try:
                parsed_date = datetime.date.fromisoformat(session_date_str)
            except (ValueError, TypeError):
                metadata_map[speaker_id] = {"error": f"Invalid date: {session_date_str}"}
                continue

            meta = (
                await spk_repo.get_speaker_with_faction(clean, parsed_date)
                or await spk_repo.search_speaker_by_name_fragment(clean, parsed_date)
            )
            metadata_map[speaker_id] = _serialize(meta) if meta else {
                "error": f"Speaker not found: {speaker_id}"
            }

        # ── Step 4: merge ────────────────────────────────────────────
        # Rename segment-level 'role' → 'utterance_role' to prevent the LLM
        # from confusing the XML utterance role (chair/regular) with the
        # speaker's parliamentary role stored in speaker_metadata.role.
        enriched = []
        for seg in segments:
            sid = seg.get("speaker_id") or ""
            seg_clean = {
                ("utterance_role" if k == "role" else k): v
                for k, v in seg.items()
            }
            enriched.append({
                **seg_clean,
                **context_map.get(seg.get("segment_id", ""), {}),
                "speaker_metadata": metadata_map.get(sid, {}),
            })

        payload = {
            "results": enriched,
            "total": len(enriched),
            "is_fallback_active": is_fallback,
        }

        try:
            redis = await get_redis()
            await redis.set(
                cache_key,
                json.dumps(payload, default=str, ensure_ascii=False),
                ex=settings.redis_ttl,
            )
        except Exception:
            pass

        return payload

    def _run(self, query: str) -> dict:
        return asyncio.run(self._arun(query))
