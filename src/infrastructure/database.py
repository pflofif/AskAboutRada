import asyncio

import asyncpg
import redis.asyncio as aioredis

from config.settings import settings

# Keyed by event-loop id so each asyncio.run() context gets its own pool.
# asyncpg pools are tied to the event loop they were created in; reusing a pool
# across loops causes ConnectionDoesNotExistError / "another operation in progress".
_pools: dict[int, asyncpg.Pool] = {}
_redis_clients: dict[int, aioredis.Redis] = {}


async def get_db_pool() -> asyncpg.Pool:
    """Returns a connection pool bound to the current running event loop."""
    loop = asyncio.get_running_loop()
    loop_id = id(loop)
    pool = _pools.get(loop_id)
    if pool is None or pool._closed:
        pool = await asyncpg.create_pool(
            settings.database_url,
            min_size=1,
            max_size=10,
            command_timeout=60,
            max_inactive_connection_lifetime=300.0,
        )
        _pools[loop_id] = pool
    return pool


async def get_redis() -> aioredis.Redis:
    """Returns a Redis client bound to the current running event loop."""
    loop = asyncio.get_running_loop()
    loop_id = id(loop)
    client = _redis_clients.get(loop_id)
    if client is None:
        client = aioredis.from_url(
            settings.redis_url,
            encoding="utf-8",
            decode_responses=True,
        )
        _redis_clients[loop_id] = client
    return client


async def close_connections() -> None:
    """Graceful shutdown for the current event loop's pool and Redis client."""
    loop = asyncio.get_running_loop()
    loop_id = id(loop)
    pool = _pools.pop(loop_id, None)
    if pool:
        await pool.close()
    client = _redis_clients.pop(loop_id, None)
    if client:
        await client.aclose()
