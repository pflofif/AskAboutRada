"""
Unit tests for preprocess_enriched_results().

Tests the deterministic Python layer that runs before any LLM sees tokens.
Covers bill_id regex extraction, confidence scoring, and fallback propagation.
"""
import json

import pytest

from askaboutrada.preprocessing import preprocess_enriched_results


def _seg(
    segment_id: str,
    text: str,
    session_date: str = "2021-07-01",
    file_name: str = "ParlaMint-UA_2021-07-01-m1.xml",
    similarity: float = 0.75,
    speaker_metadata: dict | None = None,
) -> dict:
    """Helper: build a minimal enriched segment dict."""
    return {
        "segment_id": segment_id,
        "text": text,
        "session_date": session_date,
        "file_name": file_name,
        "speaker_id": "ТестовийДепутат.1980",
        "similarity": similarity,
        "speaker_metadata": speaker_metadata
        or {"full_name": "Тестовий Депутат", "faction": "Тест", "role": "member"},
        "prev_segments": [],
        "next_segments": [],
    }


# ── bill_id extraction ────────────────────────────────────────────────────────

def test_bill_id_extracted_from_segment_text():
    raw = {
        "results": [_seg("s1", "законопроект 5599 про щось важливе")],
        "is_fallback_active": False,
    }
    doc_ctx = json.loads(preprocess_enriched_results(raw)["document_context_json"])
    assert doc_ctx["bill_id"] == "5599"


def test_bill_id_extracted_with_number_sign():
    raw = {
        "results": [_seg("s1", "реєстраційний номер № 10037 підготовлений до другого читання")],
        "is_fallback_active": False,
    }
    doc_ctx = json.loads(preprocess_enriched_results(raw)["document_context_json"])
    assert doc_ctx["bill_id"] == "10037"


def test_bill_id_none_when_absent():
    raw = {
        "results": [_seg("s1", "загальна дискусія без номера законопроекту")],
        "is_fallback_active": False,
    }
    doc_ctx = json.loads(preprocess_enriched_results(raw)["document_context_json"])
    assert doc_ctx["bill_id"] is None


# ── system_control ────────────────────────────────────────────────────────────

def test_fallback_active_propagates():
    """is_fallback_active=True from the search tool must reach system_control."""
    raw = {
        "results": [_seg("s1", "текст")],
        "is_fallback_active": True,
    }
    sys_ctrl = json.loads(preprocess_enriched_results(raw)["system_control_json"])
    assert sys_ctrl["is_fallback_active"] is True


def test_fallback_inactive_by_default():
    raw = {
        "results": [_seg("s1", "текст")],
        "is_fallback_active": False,
    }
    sys_ctrl = json.loads(preprocess_enriched_results(raw)["system_control_json"])
    assert sys_ctrl["is_fallback_active"] is False


def test_confidence_is_top5_mean():
    """Confidence score must equal the mean of the top-5 similarity values."""
    sims = [0.90, 0.85, 0.80, 0.75, 0.70, 0.50, 0.40]
    raw = {
        "results": [_seg(f"s{i}", "текст", similarity=s) for i, s in enumerate(sims)],
        "is_fallback_active": False,
    }
    sys_ctrl = json.loads(preprocess_enriched_results(raw)["system_control_json"])
    expected = round(sum([0.90, 0.85, 0.80, 0.75, 0.70]) / 5, 2)
    assert sys_ctrl["confidence_score"] == expected


def test_confidence_with_fewer_than_5_segments():
    """When fewer than 5 segments exist, mean is computed over all of them."""
    raw = {
        "results": [_seg("s1", "текст", similarity=0.6), _seg("s2", "текст2", similarity=0.5)],
        "is_fallback_active": False,
    }
    sys_ctrl = json.loads(preprocess_enriched_results(raw)["system_control_json"])
    expected = round((0.6 + 0.5) / 2, 2)
    assert sys_ctrl["confidence_score"] == expected


# ── segments_json shape ───────────────────────────────────────────────────────

def test_segments_json_has_required_fields():
    """Every entry in segments_json must expose the fields the LLM needs."""
    raw = {
        "results": [_seg("seg1", "тестовий текст")],
        "is_fallback_active": False,
    }
    segments = json.loads(preprocess_enriched_results(raw)["segments_json"])
    assert len(segments) == 1
    seg = segments[0]
    for field in ("segment_id", "text", "speaker", "session_date"):
        assert field in seg, f"Missing field: {field}"
    assert seg["speaker"]["id"] == "ТестовийДепутат.1980"


def test_speaker_error_metadata_uses_fallback_values():
    """If speaker_metadata contains 'error', safe defaults must be used."""
    raw = {
        "results": [
            _seg(
                "seg1",
                "текст",
                speaker_metadata={"error": "Speaker not found: XYZ"},
            )
        ],
        "is_fallback_active": False,
    }
    segments = json.loads(preprocess_enriched_results(raw)["segments_json"])
    speaker = segments[0]["speaker"]
    assert speaker["name"] == "Невідомий депутат"
    assert speaker["faction"] is None
