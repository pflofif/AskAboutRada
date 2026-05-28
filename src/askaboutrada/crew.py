import json
from typing import Any

from crewai import Agent, Crew, LLM, Process, Task
from crewai.project import CrewBase, agent, before_kickoff, crew, task
from crewai.agents.agent_builder.base_agent import BaseAgent

from config.settings import settings
from domain.models import AnalysisOutput
from askaboutrada.tools.enriched_search_tool import EnrichedSearchTool
from askaboutrada.tools.evidence_verification_tool import EvidenceVerificationTool, set_current_segments
from askaboutrada.preprocessing import preprocess_enriched_results


def _validate_analysis_output(output: Any) -> tuple[bool, Any]:
    try:
        raw = output.raw if hasattr(output, "raw") else output

        if isinstance(raw, AnalysisOutput):
            validated = raw
        elif isinstance(raw, dict):
            validated = AnalysisOutput(**raw)
        else:
            text = str(raw).strip()
            if text.startswith("```"):
                text = text.split("\n", 1)[-1].rsplit("```", 1)[0].strip()
            validated = AnalysisOutput(**json.loads(text))

        if len(validated.analysis) < 5:
            return (False, "Аналіз повинен містити мінімум 5 спікерів. Додай більше учасників дискусії.")

        speaker_ids = [a.speaker.id for a in validated.analysis]
        if len(speaker_ids) != len(set(speaker_ids)):
            return (False, "Кожен спікер повинен з'являтися лише один раз.")

        sequential = [sid for sid in speaker_ids if sid.strip().isdigit()]
        if sequential:
            return (
                False,
                f"Поле speaker.id містить вигадані числові значення {sequential}. "
                "Використовуй реальний speaker_id із сегментів (кириличний рядок).",
            )

        return (True, validated.model_dump_json())
    except Exception as e:
        return (False, f"Помилка валідації: {str(e)}")


def _validate_verification_output(output: Any) -> tuple[bool, Any]:
    """Schema-only guardrail for verification_task.

    The analysis_task guardrail already enforced speaker count and ID rules.
    Here we only ensure the output is a structurally valid AnalysisOutput so
    that downstream consumers (API, bot) can safely deserialise it.
    """
    try:
        raw = output.raw if hasattr(output, "raw") else output

        if isinstance(raw, AnalysisOutput):
            return (True, raw.model_dump_json())
        elif isinstance(raw, dict):
            validated = AnalysisOutput(**raw)
        else:
            text = str(raw).strip()
            if text.startswith("```"):
                text = text.split("\n", 1)[-1].rsplit("```", 1)[0].strip()
            validated = AnalysisOutput(**json.loads(text))

        return (True, validated.model_dump_json())
    except Exception as e:
        return (False, f"Помилка валідації схеми верифікатора: {str(e)}")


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
        # Cache raw segments for EvidenceVerificationTool so it never receives
        # the full payload as a JSON argument (avoids tool-call truncation).
        set_current_segments(raw.get("results", []))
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

    @agent
    def fact_checker(self) -> Agent:
        return Agent(
            config=self.agents_config["fact_checker"],  # type: ignore[index]
            llm=self._llm_pro(),
            tools=[EvidenceVerificationTool()],
            verbose=True,
            max_iter=3,
        )

    @task
    def analysis_task(self) -> Task:
        return Task(
            config=self.tasks_config["analysis_task"],
            guardrail=_validate_analysis_output,
        )

    @task
    def verification_task(self) -> Task:
        return Task(
            config=self.tasks_config["verification_task"],  # type: ignore[index]
            context=[self.analysis_task()],
            guardrail=_validate_verification_output,
        )

    @crew
    def crew(self) -> Crew:
        return Crew(
            agents=self.agents,
            tasks=self.tasks,
            process=Process.sequential,
            verbose=True,
        )
