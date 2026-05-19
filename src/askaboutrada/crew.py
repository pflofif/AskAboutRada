import json
from typing import Any

from crewai import Agent, Crew, LLM, Process, Task
from crewai.project import CrewBase, agent, before_kickoff, crew, task
from crewai.agents.agent_builder.base_agent import BaseAgent

from config.settings import settings
from domain.models import AnalysisOutput
from askaboutrada.tools.enriched_search_tool import EnrichedSearchTool
from askaboutrada.preprocessing import preprocess_enriched_results


def _validate_analysis_output(output: Any) -> tuple[bool, Any]:
    """Guardrail: enforces AnalysisOutput schema and business rules."""
    try:
        raw = output.raw if hasattr(output, "raw") else output

        # When output_pydantic is set the agent may return a BaseModel directly;
        # model_dump_json() stores the JSON string in task_output.raw but
        # occasionally the object itself leaks through — handle all cases.
        if isinstance(raw, AnalysisOutput):
            validated = raw
        elif isinstance(raw, dict):
            validated = AnalysisOutput(**raw)
        else:
            # Strip possible markdown code-fence wrapping
            text = str(raw).strip()
            if text.startswith("```"):
                text = text.split("\n", 1)[-1].rsplit("```", 1)[0].strip()
            validated = AnalysisOutput(**json.loads(text))

        if len(validated.analysis) < 5:
            return (False, "Аналіз повинен містити мінімум 5 спікерів. Додай більше учасників дискусії.")

        speaker_ids = [a.speaker.id for a in validated.analysis]
        if len(speaker_ids) != len(set(speaker_ids)):
            return (False, "Кожен спікер повинен з'являтися лише один раз.")

        # Reject invented sequential IDs like "1", "2", "3"
        sequential = [sid for sid in speaker_ids if sid.strip().isdigit()]
        if sequential:
            return (
                False,
                f"Поле speaker.id містить вигадані числові значення {sequential}. "
                "Використовуй реальний speaker_id із сегментів (кириличний рядок).",
            )

        # Enforce minimum summary length (~80 words)
        if len(validated.summary.split()) < 80:
            return (
                False,
                f"Summary занадто короткий ({len(validated.summary.split())} слів). "
                "Розшир до 7-10 речень (~120+ слів).",
            )

        # Return a JSON *string* so CrewAI's success path can properly
        # re-populate task_output.raw and task_output.pydantic via
        # _export_output(str).  Returning a dict/object causes TaskOutput
        # validation to fail (raw must be str).
        return (True, validated.model_dump_json())
    except Exception as e:
        return (False, f"Помилка валідації: {str(e)}")


@CrewBase
class Askaboutrada():
    """Askaboutrada crew"""

    agents: list[BaseAgent]
    tasks: list[Task]

    def _llm_pro(self) -> LLM:
        return LLM(
            model="openai/gpt-4o",
            base_url=settings.api_base,
            temperature=0.4,
            max_tokens=8000,
        )

    @before_kickoff
    def fetch_and_preprocess(self, inputs: dict) -> dict:
        """
        DB search + data preparation — pure Python, zero LLM tokens spent.

        Calls EnrichedSearchTool directly (bypassing agent overhead), then
        flattens speaker metadata, extracts document_context and
        system_control so the analyst LLM only needs to draw conclusions.
        """
        tool = EnrichedSearchTool()
        raw = tool._run(inputs["query"])
        processed = preprocess_enriched_results(raw)
        return {**inputs, **processed}

    @agent
    def legal_analyst(self) -> Agent:
        return Agent(
            config=self.agents_config["legal_analyst"],  # type: ignore[index]
            llm=self._llm_pro(),
            tools=[],
            verbose=True,
            max_iter=15,
        )

    @task
    def analysis_task(self) -> Task:
        # output_pydantic intentionally omitted: when set, the agent uses
        # OpenAI structured-output mode and returns a BaseModel object instead
        # of a raw string.  CrewAI's guardrail-retry path does not handle
        # BaseModel agent responses and crashes with a TaskOutput ValidationError.
        # The guardrail returns a JSON string on success so CrewAI re-exports
        # the pydantic model correctly via _export_output.
        return Task(
            config=self.tasks_config["analysis_task"],  # type: ignore[index]
            guardrail=_validate_analysis_output,
        )

    @crew
    def crew(self) -> Crew:
        return Crew(
            agents=self.agents,
            tasks=self.tasks,
            process=Process.sequential,
            verbose=True,
        )
