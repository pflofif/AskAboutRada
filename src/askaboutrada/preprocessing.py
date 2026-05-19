"""
preprocessing.py — pure-Python data preparation before the LLM sees anything.

Takes the raw dict returned by EnrichedSearchTool and produces three
JSON strings ready for CrewAI task-description interpolation:

  segments_json         — simplified segment list (speaker fields already flat)
  document_context_json — bill_id / session_date / source_file
  system_control_json   — confidence_score / is_fallback_active
"""
import json
import re
from collections import Counter

_BILL_RE = re.compile(
    r"(?:"
    r"законопроект[иу]?|законопроєкт[иу]?|проект\s+закону"
    r"|реєстраційни[йх]\s+номер[аіиів]*"
    r"|реєстровий\s+номер"
    r"|№"
    r")\s*(?:№\s*)?(\d{4,5})",
    re.IGNORECASE,
)


def preprocess_enriched_results(raw: dict) -> dict:
    results: list[dict] = raw.get("results") or []
    is_fallback: bool = bool(raw.get("is_fallback_active", False))

    # ── 1. Flatten each segment ────────────────────────────────────────────
    clean_segments: list[dict] = []
    for seg in results:
        meta: dict = seg.get("speaker_metadata") or {}
        has_error = "error" in meta

        # Flatten prev/next into readable strings — no nested objects for LLM
        prev_text = " / ".join(
            s["text"] for s in (seg.get("prev_segments") or []) if s.get("text")
        )
        next_text = " / ".join(
            s["text"] for s in (seg.get("next_segments") or []) if s.get("text")
        )

        clean_segments.append(
            {
                "segment_id": seg.get("segment_id", ""),
                "text": seg.get("text", ""),
                "session_date": seg.get("session_date", ""),
                # speaker fields already resolved — LLM just copies them as-is
                "speaker": {
                    "id": seg.get("speaker_id", ""),
                    "name": (
                        meta.get("full_name", "Невідомий депутат")
                        if not has_error
                        else "Невідомий депутат"
                    ),
                    "faction": meta.get("faction") if not has_error else None,
                    "role": (
                        meta.get("role", "member") if not has_error else "member"
                    ),
                    "image_url": meta.get("image_url") if not has_error else None,
                },
                "prev_context": prev_text,
                "next_context": next_text,
            }
        )

    # ── 2. Extract document_context ────────────────────────────────────────
    dates = [s.get("session_date") for s in results if s.get("session_date")]
    files = [
        s.get("file_name") or s.get("source_file")
        for s in results
        if s.get("file_name") or s.get("source_file")
    ]
    main_date: str = Counter(dates).most_common(1)[0][0] if dates else ""
    main_file: str = Counter(files).most_common(1)[0][0] if files else ""

    # Regex bill-ID search across segment texts and their context snippets
    bill_id: str | None = None
    all_texts = [s.get("text", "") for s in results]
    for seg in results:
        for ctx in (seg.get("prev_segments") or []) + (seg.get("next_segments") or []):
            all_texts.append(ctx.get("text", ""))
    for text in all_texts:
        m = _BILL_RE.search(text)
        if m:
            bill_id = m.group(1)
            break

    document_context = {
        "bill_id": bill_id,
        "session_date": main_date,
        "source_file": main_file,
    }

    # ── 3. Compute system_control ──────────────────────────────────────────
    # Top-5 mean gives a more meaningful confidence — reflects the quality
    # of the best-matching segments, not diluted by lower-ranked ones.
    sims = sorted(
        (float(s["similarity"]) for s in results if s.get("similarity") is not None),
        reverse=True,
    )
    top = sims[:5] if sims else []
    confidence = round(sum(top) / len(top), 2) if top else 0.0

    system_control = {
        "confidence_score": confidence,
        "is_fallback_active": is_fallback,
    }

    return {
        "segments_json": json.dumps(clean_segments, ensure_ascii=False),
        "document_context_json": json.dumps(document_context, ensure_ascii=False),
        "system_control_json": json.dumps(system_control, ensure_ascii=False),
    }
