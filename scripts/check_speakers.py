"""
Debug: test EnrichedSearchTool lookup exactly as the tool does it, for the deoligarchization query.
Also checks Redis cache.
"""
import asyncio
import datetime
import sys
sys.path.insert(0, "src")

import asyncpg
from config.settings import settings


async def main():
    conn = await asyncpg.connect(settings.database_url)

    # 1. Check what session_date looks like in segments table
    print("=== session_date format in segments ===")
    rows = await conn.fetch(
        "SELECT segment_id, speaker_id, session_date, pg_typeof(session_date) "
        "FROM segments WHERE speaker_id ILIKE '%Сюмар%' OR speaker_id ILIKE '%Стефанчук%' "
        "LIMIT 5"
    )
    for r in rows:
        print(dict(r))

    # 2. Check Redis cache for the query
    import redis.asyncio as aioredis
    import hashlib, json
    query = "законопроект 5599 про олігархів деолігархізація"
    cache_key = "enriched:" + hashlib.sha256(query.encode()).hexdigest()
    r = aioredis.from_url(settings.redis_url)
    cached = await r.get(cache_key)
    if cached:
        data = json.loads(cached)
        print(f"\n=== Redis cache HIT (total={data['total']}) ===")
        for i, seg in enumerate(data["results"]):
            sid = seg.get("speaker_id", "")
            meta = seg.get("speaker_metadata", {})
            print(f"  [{i}] {sid} | utterance_role={seg.get('role')} | meta_full_name={meta.get('full_name')} | meta_faction={meta.get('faction')} | meta_image={meta.get('image_url')}")
    else:
        print(f"\n=== No Redis cache for key {cache_key[:20]}... ===")

    await r.aclose()
    await conn.close()

asyncio.run(main())
