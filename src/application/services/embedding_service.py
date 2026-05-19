import logging

from llama_index.embeddings.ollama import OllamaEmbedding

logger = logging.getLogger(__name__)


class EmbeddingService:
    """Encapsulates the Ollama embedding model and text preprocessing."""

    def __init__(
        self,
        base_url: str,
        model_name: str,
        request_timeout: float = 300.0,
    ) -> None:
        self._model = OllamaEmbedding(
            model_name=model_name,
            request_timeout=request_timeout,
            base_url=base_url,
            query_instruction="query: ",
            text_instruction="passage: ",
        )
        logger.info(
            "EmbeddingService initialised — model=%s base_url=%s",
            model_name,
            base_url,
        )

    @staticmethod
    def clean_text(raw: str) -> str:
        return " ".join(str(raw).replace("\x00", "").split())

    async def embed_batch(self, texts: list[str]) -> list[list[float]]:
        return await self._model.aget_text_embedding_batch(texts)

    async def embed_single(self, text: str) -> list[float]:
        return await self._model.aget_text_embedding(text)
    
    async def embed_query(self, query: str) -> list[float]:
        cleaned = self.clean_text(query)
        return await self._model.aget_query_embedding(cleaned)
