"""
Unit tests for EvidenceVerificationTool.

The tool is pure Python with no DB access: same input → same output always.
Tests cover the main error mode from iterations 1–8: a quote that appeared
to belong to a segment but was actually taken from a different session.
"""
import json

import pytest

from askaboutrada.tools.evidence_verification_tool import (
    EvidenceVerificationTool,
    set_current_segments,
)

# Two segments from the real deoligarchization corpus used as fixtures.
_SEGMENTS = [
    {
        "segment_id": "ParlaMint-UA_2021-07-01-m1.u102.p1",
        "text": (
            "Вашій увазі з розрахуванням на вашу підтримку пропонується "
            "президентський законопроект 5599 щодо олігархів."
        ),
    },
    {
        "segment_id": "ParlaMint-UA_2021-07-13-m1.u201.p6",
        "text": (
            "Додаткові повноваження і механізми передбачені моїм законопроектом "
            "дають таку можливість і дають можливість боротися з олігархічними "
            "капіталами."
        ),
    },
]

_BASE_ANALYSIS = {
    "document_context": {
        "bill_id": "5599",
        "session_date": "2021-07-01",
        "source_file": "ParlaMint-UA_2021-07-01-m1.xml",
    },
    "summary": "Тестовий підсумок.",
    "analysis": [],
    "system_control": {"confidence_score": 0.8, "is_fallback_active": False},
}

_SEGMENTS_JSON = json.dumps(_SEGMENTS, ensure_ascii=False)


@pytest.fixture(autouse=True)
def _load_segments():
    """Populate the module-level session cache before every test."""
    set_current_segments(_SEGMENTS)


def _make_entry(seg_id: str, quote: str, speaker_id: str = "Тест.1980") -> dict:
    return {
        "speaker": {
            "id": speaker_id,
            "name": "Тестовий Депутат",
            "faction": None,
            "role": "member",
            "image_url": None,
        },
        "stance": "pro",
        "argument": "Тестовий аргумент",
        "evidence": {"segment_id": seg_id, "quote": quote},
    }


@pytest.fixture
def tool() -> EvidenceVerificationTool:
    return EvidenceVerificationTool()


# ── Positive cases ─────────────────────────────────────────────────────────────

def test_exact_quote_is_verified(tool):
    """An exact substring of segment text must be verified."""
    analysis = {
        **_BASE_ANALYSIS,
        "analysis": [
            _make_entry(
                "ParlaMint-UA_2021-07-01-m1.u102.p1",
                "законопроект 5599 щодо олігархів",
            )
        ],
    }
    result = json.loads(
        tool._run(json.dumps(analysis, ensure_ascii=False))
    )
    assert len(result["analysis"]) == 1
    assert result["system_control"]["verification_report"]["verified"] == 1
    assert result["system_control"]["verification_report"]["rejected"] == 0


def test_deterministic_same_input_same_output(tool):
    """Tool must produce identical results on repeated calls (determinism)."""
    analysis = {
        **_BASE_ANALYSIS,
        "analysis": [
            _make_entry(
                "ParlaMint-UA_2021-07-13-m1.u201.p6",
                "боротися з олігархічними капіталами",
            )
        ],
    }
    a_json = json.dumps(analysis, ensure_ascii=False)
    result1 = tool._run(a_json)
    result2 = tool._run(a_json)
    assert result1 == result2


# ── Bug #4 reproduction: quote from wrong session ─────────────────────────────

def test_quote_from_different_segment_rejected(tool):
    """
    Core regression: quote text belongs to segment 2, but segment_id points
    to segment 1. This is the cross-session mismatch seen in iterations 1–5.
    """
    analysis = {
        **_BASE_ANALYSIS,
        "analysis": [
            _make_entry(
                "ParlaMint-UA_2021-07-01-m1.u102.p1",  # segment 1's ID
                "боротися з олігархічними капіталами",   # but this text is in segment 2
            )
        ],
    }
    result = json.loads(
        tool._run(json.dumps(analysis, ensure_ascii=False))
    )
    assert len(result["analysis"]) == 0
    assert result["system_control"]["verification_report"]["rejected"] == 1


# ── Negative cases ─────────────────────────────────────────────────────────────

def test_unknown_segment_id_rejected(tool):
    """A segment_id that doesn't exist in the pre-fetched data is rejected."""
    analysis = {
        **_BASE_ANALYSIS,
        "analysis": [
            _make_entry("ParlaMint-UA_DOES_NOT_EXIST.u1.p1", "будь-яка цитата")
        ],
    }
    result = json.loads(
        tool._run(json.dumps(analysis, ensure_ascii=False))
    )
    assert len(result["analysis"]) == 0
    assert result["system_control"]["verification_report"]["rejected"] == 1


def test_fabricated_quote_rejected(tool):
    """A quote that does not appear anywhere in the segment text is rejected."""
    analysis = {
        **_BASE_ANALYSIS,
        "analysis": [
            _make_entry(
                "ParlaMint-UA_2021-07-01-m1.u102.p1",
                "абсолютно вигадана цитата яку LLM придумав",
            )
        ],
    }
    result = json.loads(
        tool._run(json.dumps(analysis, ensure_ascii=False))
    )
    assert len(result["analysis"]) == 0


# ── Mixed case ────────────────────────────────────────────────────────────────

def test_partial_verification_keeps_only_good_entries(tool):
    """Only verified entries survive; unverified ones are filtered out."""
    analysis = {
        **_BASE_ANALYSIS,
        "analysis": [
            _make_entry(
                "ParlaMint-UA_2021-07-13-m1.u201.p6",
                "боротися з олігархічними капіталами",  # real quote ✓
                speaker_id="Буймістер.1985",
            ),
            _make_entry(
                "ParlaMint-UA_2021-07-13-m1.u201.p6",
                "цей текст не існує у жодному сегменті взагалі",  # hallucinated ✗
                speaker_id="Галюцинатор.1990",
            ),
        ],
    }
    result = json.loads(
        tool._run(json.dumps(analysis, ensure_ascii=False))
    )
    assert len(result["analysis"]) == 1
    assert result["analysis"][0]["speaker"]["id"] == "Буймістер.1985"
    report = result["system_control"]["verification_report"]
    assert report["verified"] == 1
    assert report["rejected"] == 1


# ── Error handling ─────────────────────────────────────────────────────────────

def test_malformed_analysis_json_returns_error(tool):
    """Malformed analysis_json must return a JSON error dict, not raise."""
    result = json.loads(tool._run("not valid json {{"))
    assert "error" in result


def test_empty_session_cache_rejects_all(tool):
    """When session cache is empty (no @before_kickoff run), all entries are rejected."""
    set_current_segments([])  # override autouse fixture
    analysis = {
        **_BASE_ANALYSIS,
        "analysis": [
            _make_entry("ParlaMint-UA_2021-07-01-m1.u102.p1", "будь-яка цитата")
        ],
    }
    result = json.loads(tool._run(json.dumps(analysis, ensure_ascii=False)))
    assert len(result["analysis"]) == 0
    assert result["system_control"]["verification_report"]["rejected"] == 1
