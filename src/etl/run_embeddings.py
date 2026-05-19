import asyncio
import logging

import asyncpg

from application.services.embedding_service import EmbeddingService
from application.use_cases.etl.reindex_all import ReindexAllUseCase
from config.settings import settings
from infrastructure.etl.repository import SegmentRepository

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s [%(levelname)s] %(name)s: %(message)s",
)
logger = logging.getLogger(__name__)


async def main() -> None:
    logger.info("Starting standalone embedding pipeline.")

    embedding_service = EmbeddingService(
        base_url=settings.ollama_base_url,
        model_name=settings.embed_model_name,
        request_timeout=settings.embed_request_timeout,
    )

    pool = await asyncpg.create_pool(settings.database_url)
    try:
        repo = SegmentRepository(pool)
        use_case = ReindexAllUseCase(
            repo=repo,
            embedding_service=embedding_service,
            batch_size=settings.embed_batch_size,
        )
        total = await use_case.execute()
        logger.info("Pipeline complete. %d segments embedded.", total)
    finally:
        await pool.close()


if __name__ == "__main__":
    asyncio.run(main())
