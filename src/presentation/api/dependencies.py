from fastapi import Depends, Request

from application.services.embedding_service import EmbeddingService
from config.settings import settings
from infrastructure.etl.repository import SegmentRepository


def get_db_pool(request: Request):
    """Return the shared asyncpg pool attached to the application state."""
    return request.app.state.db_pool


def get_segment_repository(
    pool=Depends(get_db_pool),
) -> SegmentRepository:
    return SegmentRepository(pool)


def get_embedding_service() -> EmbeddingService:
    return EmbeddingService(
        base_url=settings.ollama_base_url,
        model_name=settings.embed_model_name,
        request_timeout=settings.embed_request_timeout,
    )
