import logging

from fastapi import APIRouter, BackgroundTasks, Depends

from application.services.embedding_service import EmbeddingService
from application.use_cases.etl.reindex_all import ReindexAllUseCase
from config.settings import settings
from infrastructure.etl.repository import SegmentRepository
from presentation.api.dependencies import get_embedding_service, get_segment_repository

router = APIRouter()
logger = logging.getLogger(__name__)


async def _run_reindex(
    repo: SegmentRepository,
    embedding_service: EmbeddingService,
) -> None:
    use_case = ReindexAllUseCase(
        repo=repo,
        embedding_service=embedding_service,
        batch_size=settings.embed_batch_size,
    )
    try:
        total = await use_case.execute()
        logger.info("Background reindex complete. %d segments embedded.", total)
    except Exception:
        logger.exception("Background reindex pipeline raised an unhandled exception.")


@router.post("/reindex-all", status_code=202)
async def reindex_all(
    background_tasks: BackgroundTasks,
    repo: SegmentRepository = Depends(get_segment_repository),
    embedding_service: EmbeddingService = Depends(get_embedding_service),
):
    background_tasks.add_task(_run_reindex, repo, embedding_service)
    return {"status": "accepted", "message": "Reindexing started in the background."}
