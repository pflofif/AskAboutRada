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
from infrastructure.etl.repository import SegmentRepository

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


class SemanticSearchToolInput(BaseModel):
    query: str = Field(..., description="The search query to find relevant segments.")


class SemanticSearchTool(BaseTool):
    name: str = "Semantic Search Tool"
    description: str = (
        "Performs semantic vector search over indexed parliamentary segments. "
        "Automatically falls back to keyword (BM25/ILIKE) search when no result exceeds "
        f"similarity {_SIMILARITY_THRESHOLD}. "
        "Returns a JSON object with a 'results' list. Each item in 'results' contains a "
        "'segment_id' field (e.g. 'ParlaMint-UA_2023-11-10-m0.u15.p3') and a "
        "'speaker_id' field (e.g. 'ДенисЛеонтійовичМалюська.1981') — copy both values "
        "EXACTLY when calling other tools. Never modify or abbreviate them."
    )
    args_schema: Type[BaseModel] = SemanticSearchToolInput

    async def _arun(self, query: str) -> dict:
        cache_key = "search:" + hashlib.sha256(query.encode()).hexdigest()
        cached = await _cache_get(cache_key)
        if cached:
            return cached

        embedding_service = EmbeddingService(
            base_url=settings.ollama_base_url,
            model_name=settings.embed_model_name,
            request_timeout=settings.embed_request_timeout,
        )
        pool = await get_db_pool()
        repo = SegmentRepository(pool)

        query_embedding = await embedding_service.embed_query(query)
        results = await repo.search_diverse(str(query_embedding))
        results = [_serialize(r) for r in results]

        max_sim = max((r.get("similarity") or 0 for r in results), default=0)
        is_fallback = not results or max_sim < _SIMILARITY_THRESHOLD

        if is_fallback:
            keyword_rows = await repo.search_by_keyword(query)
            results = [_serialize(r) for r in keyword_rows]

        payload = {
            "results": results,
            "total": len(results),
            "is_fallback_active": is_fallback,
        }

        await _cache_set(cache_key, payload)
        return payload

    def _run(self, query: str) -> dict:
        return asyncio.run(self._arun(query))