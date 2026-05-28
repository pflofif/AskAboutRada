"""Shared pytest fixtures for AskAboutRada test suite."""
import json
from pathlib import Path

import pytest

RESULTS_DIR = Path(__file__).parent.parent / "results" / "deoligarchization"


@pytest.fixture(scope="session")
def good_analysis_output() -> dict:
    """Latest (best quality) saved output — regression baseline."""
    return json.loads((RESULTS_DIR / "9_try.json").read_text(encoding="utf-8"))


@pytest.fixture(scope="session")
def early_analysis_output() -> dict:
    """First iteration output — useful for documenting the pre-fix state."""
    return json.loads((RESULTS_DIR / "1_try.json").read_text(encoding="utf-8"))
