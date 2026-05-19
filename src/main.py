import asyncio
import logging

import uvicorn

from infrastructure.database import close_connections
from presentation.api.main import app
from presentation.bot.bot import run_bot

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s [%(levelname)s] %(name)s: %(message)s",
)
logger = logging.getLogger(__name__)


async def main() -> None:
    config = uvicorn.Config(app, host="0.0.0.0", port=8000, log_level="info")
    server = uvicorn.Server(config)

    logger.info("Starting API server and Telegram bot.")
    try:
        await asyncio.gather(
            server.serve(),
            # run_bot(),
        )
    finally:
        await close_connections()


if __name__ == "__main__":
    asyncio.run(main())