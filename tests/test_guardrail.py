"""
Unit tests for _validate_analysis_output (the analysis_task guardrail).

Each test maps to a real bug observed in the 9 iterative runs and verifies
that the guardrail would have caught it.
"""
import json
from pathlib import Path

import pytest

from askaboutrada.crew import _validate_analysis_output

RESULTS_DIR = Path(__file__).parent.parent / "results" / "deoligarchization"


class _FakeOutput:
    """Minimal stand-in for CrewAI TaskOutput."""
    def __init__(self, data: dict):
        self.raw = json.dumps(data, ensure_ascii=False)


def _load(filename: str) -> dict:
    return json.loads((RESULTS_DIR / filename).read_text(encoding="utf-8"))


# ── Positive case ─────────────────────────────────────────────────────────────

def test_valid_output_passes():
    """9_try.json (best result) must pass guardrail without errors."""
    ok, result = _validate_analysis_output(_FakeOutput(_load("9_try.json")))
    assert ok, f"Guardrail rejected valid output: {result}"


# ── Bug #3: too few speakers ──────────────────────────────────────────────────

def test_too_few_speakers_rejected():
    """Analysis with <5 speakers must be rejected (seen in iterations 1–3)."""
    data = _load("9_try.json")
    data["analysis"] = data["analysis"][:3]
    ok, msg = _validate_analysis_output(_FakeOutput(data))
    assert not ok
    assert "5" in msg  # error message must mention the threshold


# ── Bug #2: hallucinated numeric speaker IDs ──────────────────────────────────

def test_numeric_speaker_ids_rejected():
    """Purely numeric IDs ('1', '42') must be rejected (seen in iteration 1)."""
    data = _load("9_try.json")
    for i, entry in enumerate(data["analysis"]):
        entry["speaker"]["id"] = str(i + 1)  # replace with "1", "2", ...
    ok, msg = _validate_analysis_output(_FakeOutput(data))
    assert not ok
    assert "speaker.id" in msg or "числові" in msg.lower()


# ── Bug: duplicate speaker IDs ────────────────────────────────────────────────

def test_duplicate_speaker_ids_rejected():
    """Each speaker must appear exactly once (duplicate = LLM hallucination)."""
    data = _load("9_try.json")
    first = data["analysis"][0]
    # Replace all entries with clones of the first (same speaker.id)
    data["analysis"] = [
        {**first, "argument": f"аргумент {i}"} for i in range(6)
    ]
    ok, msg = _validate_analysis_output(_FakeOutput(data))
    assert not ok
    assert "один раз" in msg


# ── Malformed JSON fallback ───────────────────────────────────────────────────

def test_json_wrapped_in_markdown_fences_accepted():
    """Output wrapped in ```json ... ``` code fences must still be accepted."""
    data = _load("9_try.json")
    raw_json = json.dumps(data, ensure_ascii=False)

    class _FencedOutput:
        raw = f"```json\n{raw_json}\n```"

    ok, _ = _validate_analysis_output(_FencedOutput())
    assert ok
