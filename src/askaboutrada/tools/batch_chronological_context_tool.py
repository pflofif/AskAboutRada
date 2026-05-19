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


class BatchChronologicalContextToolInput(BaseModel):
    segment_ids: list[str] = Field(
        ...,
        description=(
            "Array of segment_id strings taken verbatim from the 'segment_id' fields "
            "of SemanticSearchTool results. "
            "Example: ['ParlaMint-UA_2023-11-10-m0.u15.p3', 'ParlaMint-UA_2021-07-01-m1.u102.p1']. "
            "Never invent or modify segment_ids."
        ),
    )


class BatchChronologicalContextTool(BaseTool):
    name: str = "Batch Chronological Context Tool"
    description: str = (
        "Retrieves chronological context (2 prev + 2 next segments) for "
        "MULTIPLE segments in a single call. Much more efficient than calling "
        "ChronologicalContextTool in a loop. "
        "Input: array of segment_ids from SemanticSearchTool. "
        "Output: array of context objects, one per segment_id."
    )
    args_schema: Type[BaseModel] = BatchChronologicalContextToolInput

    async def _arun(self, segment_ids: list[str]) -> dict:
        cache_key = "batch_context:" + ",".join(sorted(segment_ids))

        try:
            redis = await get_redis()
            cached = await redis.get(cache_key)
            if cached:
                return json.loads(cached)
        except Exception:
            pass

        pool = await get_db_pool()
        repo = SegmentRepository(pool)

        results = []
        for seg_id in segment_ids:
            segment = await repo.get_segment_by_id(seg_id)
            if not segment:
                results.append({"segment_id": seg_id, "error": "Not found"})
                continue

            prev_ids = segment.get("prev_segment_ids") or []
            next_ids = segment.get("next_segment_ids") or []
            prev_segments = await repo.get_segments_by_ids(prev_ids)
            next_segments = await repo.get_segments_by_ids(next_ids)

            results.append({
                "segment_id": seg_id,
                "segment": _serialize(segment),
                "prev_segments": [_serialize(s) for s in prev_segments],
                "next_segments": [_serialize(s) for s in next_segments],
            })

        payload = {"contexts": results, "total": len(results)}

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

    def _run(self, segment_ids: list[str]) -> dict:
        return asyncio.run(self._arun(segment_ids))
