import json
from typing import Type

from crewai.tools import BaseTool
from pydantic import BaseModel, Field, ValidationError

from domain.models import AnalysisOutput


class JSONSchemaValidatorInput(BaseModel):
    json_string: str = Field(
        ...,
        description=(
            "The JSON string to validate against the AnalysisOutput schema. "
            "Must contain: document_context, summary, analysis[], system_control."
        ),
    )


class JSONSchemaValidator(BaseTool):
    name: str = "JSON Schema Validator"
    description: str = (
        "Validates a JSON string against the project's AnalysisOutput schema "
        "(document_context, summary, analysis[], system_control). "
        "If valid, returns the parsed data. "
        "If invalid, returns a structured list of field errors so the agent can "
        "correct and resubmit (self-healing loop). "
        "Always run this tool before finalising your output."
    )
    args_schema: Type[BaseModel] = JSONSchemaValidatorInput

    def _run(self, json_string: str) -> dict:
        try:
            data = json.loads(json_string)
        except json.JSONDecodeError as exc:
            return {
                "valid": False,
                "errors": [{"type": "json_parse_error", "msg": str(exc)}],
            }

        try:
            validated = AnalysisOutput(**data)
            return {"valid": True, "data": validated.model_dump()}
        except ValidationError as exc:
            return {
                "valid": False,
                "errors": exc.errors(include_url=False),
            }
