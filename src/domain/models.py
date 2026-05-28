from __future__ import annotations

from typing import Literal

from pydantic import BaseModel, Field


class DocumentContext(BaseModel):
    bill_id: str | None = None
    session_date: str
    source_file: str


class SpeakerInfo(BaseModel):
    id: str
    name: str
    faction: str | None = None
    role: str
    image_url: str | None = None


class Evidence(BaseModel):
    segment_id: str
    quote: str


class AnalysisEntry(BaseModel):
    speaker: SpeakerInfo
    stance: Literal["pro", "con", "neutral"]
    argument: str = Field(..., max_length=200)
    evidence: Evidence


class VerificationReport(BaseModel):
    total_checked: int
    verified: int
    rejected: int


class SystemControl(BaseModel):
    confidence_score: float = Field(..., ge=0.0, le=1.0)
    is_fallback_active: bool
    verification_report: VerificationReport | None = None


class AnalysisOutput(BaseModel):
    document_context: DocumentContext
    summary: str
    analysis: list[AnalysisEntry]
    system_control: SystemControl
