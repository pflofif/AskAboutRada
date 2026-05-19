import asyncio
import json
import logging
from concurrent.futures import ThreadPoolExecutor

from fastapi import APIRouter, HTTPException

from askaboutrada.crew import Askaboutrada
from domain.models import AnalysisOutput

router = APIRouter()
logger = logging.getLogger(__name__)

_executor = ThreadPoolExecutor(max_workers=4)


def _run_crew(query: str) -> AnalysisOutput:
    result = Askaboutrada().crew().kickoff(inputs={"query": query})
    if isinstance(result.pydantic, AnalysisOutput):
        return result.pydantic
    # Guardrail returns a JSON string which CrewAI stores in result.raw;
    # parse it here when pydantic is not populated directly.
    raw = result.raw
    if not raw:
        raise ValueError("Crew returned an empty result.")
    text = str(raw).strip()
    if text.startswith("```"):
        text = text.split("\n", 1)[-1].rsplit("```", 1)[0].strip()
    return AnalysisOutput(**json.loads(text))


@router.get("/query", response_model=AnalysisOutput)
async def search_by_query(query: str):
    if not query.strip():
        raise HTTPException(status_code=422, detail="Query must not be empty.")

    loop = asyncio.get_event_loop()
    try:
        result: AnalysisOutput = await loop.run_in_executor(
            _executor, _run_crew, query
        )
    except Exception as exc:
        logger.exception("Crew pipeline failed for query=%r", query)
        raise HTTPException(status_code=500, detail=str(exc))

    return result
