import asyncio
import datetime
import json
from typing import Type

from crewai.tools import BaseTool
from pydantic import BaseModel, Field

from config.settings import settings
from infrastructure.database import get_db_pool, get_redis
from infrastructure.etl.repository import SegmentRepository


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


async def _cache_get(key: str) -> dict | None:
    try:
        redis = await get_redis()
        data = await redis.get(key)
        return json.loads(data) if data else None
    except Exception:
        return None


async def _cache_set(key: str, value: dict) -> None:
    try:
        redis = await get_redis()
        await redis.set(
            key,
            json.dumps(value, default=str, ensure_ascii=False),
            ex=settings.redis_ttl,
        )
    except Exception:
        pass


class ChronologicalContextToolInput(BaseModel):
    segment_id: str = Field(
        ...,
        description=(
            "The EXACT segment_id string taken verbatim from the 'segment_id' field "
            "of a SemanticSearchTool result. "
            "Example format: 'ParlaMint-UA_2023-11-10-m0.u15.p3'. "
            "NEVER invent or guess a segment_id — only pass values already returned "
            "by SemanticSearchTool in this session."
        ),
    )


class ChronologicalContextTool(BaseTool):
    name: str = "Chronological Context Tool"
    description: str = (
        "Retrieves the 2 parliamentary speech segments immediately before and after "
        "a given segment within the same session file, to detect sarcasm, irony, or "
        "interrupted statements. "
        "IMPORTANT: the segment_id argument MUST be copied verbatim from the "
        "'segment_id' field returned by SemanticSearchTool (e.g. "
        "'ParlaMint-UA_2023-11-10-m0.u15.p3'). "
        "Do NOT construct, guess, or abbreviate segment IDs — invented IDs will "
        "always return an error and waste a tool call."
    )
    args_schema: Type[BaseModel] = ChronologicalContextToolInput

    async def _arun(self, segment_id: str) -> dict:
        cache_key = f"context:{segment_id}"
        cached = await _cache_get(cache_key)
        if cached:
            return cached

        pool = await get_db_pool()
        repo = SegmentRepository(pool)
        segment = await repo.get_segment_by_id(segment_id)
        if not segment:
            return {"error": f"Segment '{segment_id}' not found in the database."}

        prev_ids = segment.get("prev_segment_ids") or []
        next_ids = segment.get("next_segment_ids") or []
        prev_segments = await repo.get_segments_by_ids(prev_ids)
        next_segments = await repo.get_segments_by_ids(next_ids)

        result = {
            "segment": _serialize(segment),
            "prev_segments": [_serialize(s) for s in prev_segments],
            "next_segments": [_serialize(s) for s in next_segments],
        }

        await _cache_set(cache_key, result)
        return result

    def _run(self, segment_id: str) -> dict:
        return asyncio.run(self._arun(segment_id))
