import json
import datetime
from typing import Type
import asyncio

from pydantic import BaseModel, Field
from crewai.tools import BaseTool

from config.settings import settings
from infrastructure.database import get_db_pool, get_redis
from infrastructure.etl.repository import SpeakerRepository


class RelationalMetadataToolInput(BaseModel):
    speaker_id: str = Field(
        ...,
        description=(
            "The speaker_id EXACTLY as it appears in the 'speaker_id' field of a segment "
            "returned by SemanticSearchTool or ChronologicalContextTool. "
            "These are Cyrillic full-name strings with a birth-year suffix, e.g. "
            "'ДенисЛеонтійовичМалюська.1981' or 'РусланОлексійовичСтефанчук.1975'. "
            "NEVER use sequential numbers (1, 2, 3...) or any invented IDs. "
            "Copy the value character-for-character from the segment data."
        ),
    )
    session_date: str = Field(
        ...,
        description="Session date in YYYY-MM-DD format, taken from the segment's 'session_date' field.",
    )


class RelationalMetadataTool(BaseTool):
    name: str = "Relational Metadata Tool"
    description: str = (
        "Returns deputy's metadata (name, faction, role, image_url) "
        "that was active on the given session date. Uses Redis cache."
    )
    args_schema: Type[BaseModel] = RelationalMetadataToolInput

    async def _arun(self, speaker_id: str, session_date: str) -> dict:
        clean_id = speaker_id.lstrip("#")
        cache_key = f"metadata:{clean_id}:{session_date}"

        # --- try Redis cache first (graceful degradation if Redis is down) ---
        try:
            redis = await get_redis()
            cached = await redis.get(cache_key)
            if cached:
                return json.loads(cached)
        except Exception:
            pass  # Redis unavailable — fall through to DB

        # --- DB lookup ---
        try:
            parsed_date = datetime.date.fromisoformat(session_date)
        except ValueError:
            return {"error": f"Invalid session_date '{session_date}'. Expected YYYY-MM-DD."}

        pool = await get_db_pool()
        repo = SpeakerRepository(pool)
        result = await repo.get_speaker_with_faction(clean_id, parsed_date)

        if not result:
            result = await repo.search_speaker_by_name_fragment(clean_id, parsed_date)

        if not result:
            result = {"error": f"Speaker not found: {speaker_id} (looked up as '{clean_id}')."}

        # --- write back to Redis (graceful degradation) ---
        try:
            redis = await get_redis()
            await redis.set(
                cache_key,
                json.dumps(result, default=str, ensure_ascii=False),
                ex=settings.redis_ttl,
            )
        except Exception:
            pass

        return result

    def _run(self, speaker_id: str, session_date: str) -> dict:
        return asyncio.run(self._arun(speaker_id, session_date))