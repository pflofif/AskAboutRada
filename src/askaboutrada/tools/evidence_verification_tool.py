"""
EvidenceVerificationTool — deterministic quote verifier.

Given a draft analysis JSON and the pre-fetched segments JSON,
checks that every evidence.quote actually appears in its source
parliamentary segment. Entries that cannot be verified are removed.

NO database access. All data is passed in the tool call itself.
This makes the tool 100 % deterministic and trivially testable.
"""
import json
from difflib import SequenceMatcher
from typing import Type

from crewai.tools import BaseTool
from pydantic import BaseModel, Field

# Fraction of the quote that must appear as a consecutive block in the
# segment text to be considered verified. 0.72 means 72 % of the quote
# characters must be found in a single contiguous run in the source text.
_MATCH_THRESHOLD = 0.72

# Module-level session cache for the pre-fetched segments.
# Populated by the crew's @before_kickoff hook so that the tool never needs
# to receive the full segments payload as a (potentially huge) tool argument.
_current_segments: list[dict] = []


def set_current_segments(segments: list[dict]) -> None:
    """Store segments for the current query. Called once per kickoff."""
    global _current_segments
    _current_segments = segments


def _fuzzy_contains(quote: str, segment_text: str) -> tuple[bool, float]:
    """
    Return (verified, coverage_ratio) for quote vs segment_text.

    Steps:
      1. Exact substring check (fastest, handles clean quotes).
      2. Longest-matching-block coverage (handles minor punctuation diffs).
    """
    q = quote.strip().lower()
    t = segment_text.strip().lower()

    if not q:
        return True, 1.0

    # Fast path — exact substring
    if q in t:
        return True, 1.0

    # Find the longest consecutive matching block between quote and text.
    # coverage = matched_chars / len(quote)  (how much of the quote was found)
    sm = SequenceMatcher(None, q, t, autojunk=False)
    match = sm.find_longest_match(0, len(q), 0, len(t))
    coverage = match.size / len(q)

    return coverage >= _MATCH_THRESHOLD, round(coverage, 3)


class EvidenceVerificationInput(BaseModel):
    analysis_json: str = Field(
        ...,
        description="The complete draft analysis JSON string produced by legal_analyst.",
    )


class EvidenceVerificationTool(BaseTool):
    name: str = "evidence_verifier"
    description: str = (
        "Verifies that every quote in the draft analysis actually appears in its "
        "source parliamentary segment. Pass the complete analysis_json (the full "
        "JSON string from the previous task output). "
        "Returns a corrected analysis JSON where unverified entries are removed and "
        "system_control gains a verification_report field."
    )
    args_schema: Type[BaseModel] = EvidenceVerificationInput

    def _run(self, analysis_json: str) -> str:
        try:
            analysis: dict = json.loads(analysis_json)
        except json.JSONDecodeError as exc:
            return json.dumps({"error": f"Cannot parse analysis_json: {exc}"})

        segments = _current_segments

        seg_lookup: dict[str, str] = {
            s["segment_id"]: s.get("text", "")
            for s in segments
            if "segment_id" in s
        }

        verified_entries: list[dict] = []
        rejected: list[dict] = []

        for entry in analysis.get("analysis", []):
            evidence = entry.get("evidence", {})
            seg_id = evidence.get("segment_id", "")
            quote = evidence.get("quote", "")
            seg_text = seg_lookup.get(seg_id, "")

            if not seg_text:
                rejected.append({
                    "segment_id": seg_id,
                    "reason": "segment_id not found in pre-fetched segments",
                })
                continue

            verified, ratio = _fuzzy_contains(quote, seg_text)

            if verified:
                verified_entries.append(entry)
            else:
                rejected.append({
                    "segment_id": seg_id,
                    "quote_preview": quote[:80],
                    "match_ratio": ratio,
                    "reason": "quote not found in source segment",
                })

        result = {
            "document_context": analysis.get("document_context"),
            "summary": analysis.get("summary"),
            "analysis": verified_entries,
            "system_control": {
                **analysis.get("system_control", {}),
                "verification_report": {
                    "total_checked": len(analysis.get("analysis", [])),
                    "verified": len(verified_entries),
                    "rejected": len(rejected),
                },
            },
        }
        return json.dumps(result, ensure_ascii=False)
