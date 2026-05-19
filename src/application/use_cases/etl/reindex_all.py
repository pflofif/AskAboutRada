import logging

from application.services.embedding_service import EmbeddingService
from infrastructure.etl.repository import SegmentRepository

logger = logging.getLogger(__name__)


class ReindexAllUseCase:
    """
    Iterates over un-embedded segments in batches, generates embeddings via
    OllamaEmbedding, and persists them back to the database.

    Resilience strategy:
    - If a whole batch fails, the use case falls back to row-by-row processing.
    - Any individual row that still fails is marked ``is_failed = TRUE`` so it
      is skipped in subsequent runs and does not block the pipeline.
    """

    def __init__(
        self,
        repo: SegmentRepository,
        embedding_service: EmbeddingService,
        batch_size: int = 100,
    ) -> None:
        self._repo = repo
        self._embedding_service = embedding_service
        self._batch_size = batch_size

    async def execute(self) -> int:
        """Run the full reindex pipeline and return the total number of embedded rows."""
        total_processed = 0

        while True:
            rows = await self._repo.get_unprocessed_batch(self._batch_size)
            if not rows:
                logger.info("All segments processed. Total embedded: %d", total_processed)
                break

            ids = [r["id"] for r in rows]
            clean_texts = [self._embedding_service.clean_text(r["text"]) for r in rows]

            try:
                embeddings = await self._embedding_service.embed_batch(clean_texts)
                await self._repo.update_embeddings(list(zip(ids, embeddings)))
                total_processed += len(ids)
                logger.info("Progress: %d segments embedded.", total_processed)

            except Exception as exc:
                logger.warning(
                    "Batch failed near ID %d (%s). Switching to row-by-row fallback.",
                    ids[0],
                    exc,
                )
                for seg_id, text in zip(ids, clean_texts):
                    try:
                        embedding = await self._embedding_service.embed_single(text)
                        await self._repo.update_embeddings([(seg_id, embedding)])
                        total_processed += 1
                    except Exception as row_exc:
                        logger.error(
                            "Row ID %d could not be embedded and will be marked as failed: %s",
                            seg_id,
                            row_exc,
                        )
                        await self._repo.mark_as_failed(seg_id)

        return total_processed
