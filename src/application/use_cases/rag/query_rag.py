import logging

from application.services.embedding_service import EmbeddingService
from infrastructure.etl.repository import SegmentRepository

logger = logging.getLogger(__name__)

class QueryRagUseCase:
    def __init__(
        self,
        repo: SegmentRepository,
        embedding_service: EmbeddingService,
    ):
        self.repo = repo
        self.embedding_service = embedding_service

    async def execute(self, query: str) -> list[dict]:
        query_embedding = await self.embedding_service.embed_query(query)
        rows = await self.repo.search_by_similarity(str(query_embedding))
        return [dict(row) for row in rows] 