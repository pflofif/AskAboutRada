import asyncio
import logging
from pathlib import Path

import asyncpg

from config.settings import settings
from infrastructure.etl.service import ETLService

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s [%(levelname)s] %(name)s: %(message)s",
)
logger = logging.getLogger(__name__)

async def run_etl(data_dir: str = "data/parlamint") -> None:
    data_path = Path(data_dir)
    if not data_path.exists():
        logger.error("Data directory not found: %s", data_path.resolve())
        return

    logger.info("Connecting to database.")
    pool = await asyncpg.create_pool(settings.database_url)
    try:
        service = ETLService(pool)

        logger.info("Phase 1 — Loading speakers and affiliations.")
        speaker_count = await service.load_speakers(data_path)
        logger.info("Phase 1 complete — %d speakers loaded.", speaker_count)

        logger.info("Phase 2 — Loading session segments.")
        segment_count = await service.load_segments(data_path)
        logger.info("Phase 2 complete — %d segments loaded.", segment_count)

        logger.info("ETL finished. Embedding step is intentionally skipped.")
    except Exception:
        logger.exception("ETL pipeline failed with an unhandled exception.")
        raise
    finally:
        await pool.close()
        logger.info("Database connection pool closed.")


if __name__ == "__main__":
    asyncio.run(run_etl())
