"""
Regression tests: all 9 saved query results must pass AnalysisOutput schema
validation. If future refactoring breaks the output contract, these fail first.
"""
import json
from pathlib import Path

import pytest

from domain.models import AnalysisOutput

RESULTS_DIR = Path(__file__).parent.parent / "results" / "deoligarchization"


@pytest.mark.parametrize("filename", [f"{i}_try.json" for i in range(1, 10)])
def test_schema_valid(filename):
    """Every saved result must deserialise into a valid AnalysisOutput."""
    data = json.loads((RESULTS_DIR / filename).read_text(encoding="utf-8"))
    output = AnalysisOutput.model_validate(data)
    assert output.analysis, f"{filename}: analysis array is empty"
    assert 0.0 <= output.system_control.confidence_score <= 1.0


def test_latest_output_is_ukrainian():
    """The most recent result must be in Ukrainian (Cyrillic characters)."""
    data = json.loads((RESULTS_DIR / "9_try.json").read_text(encoding="utf-8"))
    output = AnalysisOutput.model_validate(data)
    assert any(ord(c) > 1000 for c in output.summary), (
        "Summary should be in Ukrainian (Cyrillic). Found: " + output.summary[:60]
    )


def test_latest_output_has_cyrillic_speaker_ids():
    """Speaker IDs in the latest result must be Cyrillic, not numeric/Latin."""
    data = json.loads((RESULTS_DIR / "9_try.json").read_text(encoding="utf-8"))
    output = AnalysisOutput.model_validate(data)
    for entry in output.analysis:
        assert not entry.speaker.id.strip().isdigit(), (
            f"Numeric speaker ID found: {entry.speaker.id}"
        )
        assert any(ord(c) > 1000 for c in entry.speaker.id), (
            f"Non-Cyrillic speaker ID: {entry.speaker.id}"
        )


def test_latest_output_has_enough_speakers():
    """Final output must satisfy the guardrail minimum of 5 unique speakers."""
    data = json.loads((RESULTS_DIR / "9_try.json").read_text(encoding="utf-8"))
    output = AnalysisOutput.model_validate(data)
    speaker_ids = [e.speaker.id for e in output.analysis]
    assert len(speaker_ids) >= 5, f"Expected ≥5 speakers, got {len(speaker_ids)}"
    assert len(speaker_ids) == len(set(speaker_ids)), "Duplicate speaker IDs found"
