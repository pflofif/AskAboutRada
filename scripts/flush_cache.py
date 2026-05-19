import asyncio, sys
sys.path.insert(0, "src")
from config.settings import settings
import redis.asyncio as aioredis

async def main():
    client = aioredis.from_url(settings.redis_url)
    await client.flushdb()
    print("Cache flushed")
    await client.aclose()

asyncio.run(main())
