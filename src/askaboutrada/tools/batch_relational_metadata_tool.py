import asyncio
import datetime
import json
from typing import Type

from crewai.tools import BaseTool
from pydantic import BaseModel, Field

from config.settings import settings
from infrastructure.database import get_db_pool, get_redis
from infrastructure.etl.repository import SpeakerRepository


class SpeakerLookup(BaseModel):
    speaker_id: str = Field(
        ...,
        description=(
            "The EXACT speaker_id string from the segment "
            "(e.g. 'ДенисЛеонтійовичМалюська.1981')."
        ),
    )
    session_date: str = Field(
        ...,
        description="Session date in YYYY-MM-DD format from the segment's 'session_date' field.",
    )


class BatchRelationalMetadataToolInput(BaseModel):
    speakers: list[SpeakerLookup] = Field(
        ...,
        description=(
            "Array of {speaker_id, session_date} objects for all unique speakers. "
            "Each speaker_id must be copied verbatim from the segment data."
        ),
    )


class BatchRelationalMetadataTool(BaseTool):
    name: str = "Batch Relational Metadata Tool"
    description: str = (
        "Fetches deputy metadata (name, faction, role, image_url) for "
        "MULTIPLE speakers in a single call. Much more efficient than looping "
        "over RelationalMetadataTool. "
        "Input: array of {speaker_id, session_date} pairs for all unique speakers. "
        "Output: array of metadata objects, one per speaker."
    )
    args_schema: Type[BaseModel] = BatchRelationalMetadataToolInput

    async def _arun(self, speakers: list[dict]) -> dict:
        pool = await get_db_pool()
        repo = SpeakerRepository(pool)

        # Deduplicate by speaker_id, keeping the latest session_date per speaker.
        # This guards against the LLM sending duplicate entries.
        seen: dict[str, str] = {}  # speaker_id → latest session_date
        for item in speakers:
            sid = item.get("speaker_id", "")
            date_str = item.get("session_date", "")
            if sid not in seen or date_str > seen[sid]:
                seen[sid] = date_str

        results = []
        for speaker_id, session_date_str in seen.items():
            clean_id = speaker_id.lstrip("#")
            cache_key = f"metadata:{clean_id}:{session_date_str}"

            # Try Redis cache first
            cached = None
            try:
                redis = await get_redis()
                raw = await redis.get(cache_key)
                if raw:
                    cached = json.loads(raw)
            except Exception:
                pass

            if cached is not None:
                results.append({"speaker_id": speaker_id, "metadata": cached})
                continue

            # DB lookup
            try:
                parsed_date = datetime.date.fromisoformat(session_date_str)
            except ValueError:
                results.append({
                    "speaker_id": speaker_id,
                    "metadata": {"error": f"Invalid session_date '{session_date_str}'."},
                })
                continue

            metadata = await repo.get_speaker_with_faction(clean_id, parsed_date)
            if not metadata:
                metadata = await repo.search_speaker_by_name_fragment(clean_id, parsed_date)
            if not metadata:
                metadata = {"error": f"Speaker not found: {speaker_id}"}

            # Write back to cache
            try:
                redis = await get_redis()
                await redis.set(
                    cache_key,
                    json.dumps(metadata, default=str, ensure_ascii=False),
                    ex=settings.redis_ttl,
                )
            except Exception:
                pass

            results.append({"speaker_id": speaker_id, "metadata": metadata})

        return {"speakers": results, "total": len(results)}

    def _run(self, speakers: list[dict]) -> dict:
        return asyncio.run(self._arun(speakers))
