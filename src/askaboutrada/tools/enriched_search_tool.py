"""
EnrichedSearchTool — single tool that replaces three separate tools and the
metadata_integrator agent.

Pipeline (all pure Python, no LLM):
  1. Embed query via Ollama
  2. Diversity-aware semantic search (search_diverse)
     → keyword fallback if similarity < threshold
  3. Batch chronological context  (prev/next segments per hit)
  4. Batch speaker metadata       (deduplication + fuzzy lookup)
  5. Merge and return fully enriched segment list
"""
import asyncio
import datetime
import hashlib
import json
from typing import Type

from crewai.tools import BaseTool
from pydantic import BaseModel, Field

from application.services.embedding_service import EmbeddingService
from config.settings import settings
from infrastructure.database import get_db_pool, get_redis
from infrastructure.etl.repository import SegmentRepository, SpeakerRepository

_SIMILARITY_THRESHOLD = 0.50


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

        # ── Step 1: semantic search ──────────────────────────────────
        query_embedding = await embedding_service.embed_query(query)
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
