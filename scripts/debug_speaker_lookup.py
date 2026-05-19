"""
Diagnostic script: test speaker_id normalization strategies against the DB.

Run with:
    uv run python scripts/debug_speaker_lookup.py
"""
import asyncio
import re
import sys
from pathlib import Path

# Resolve src/ on the path
sys.path.insert(0, str(Path(__file__).parent.parent / "src"))

import asyncpg
from config.settings import settings


# ---------------------------------------------------------------------------
# Name extraction helpers
# ---------------------------------------------------------------------------

CYRILLIC_WORD = re.compile(r"[А-ЯІЇЄҐ][а-яіїєґ'ʼ\-]+")


def extract_surname(compound_id: str) -> str:
    """
    Extract the surname (last capitalized Cyrillic word) from a compound ID.
    e.g. 'ОленаМошенець.1981' → 'Мошенець'
         'ДенисЛеонтійовичМалюська.1981' → 'Малюська'
         'РусланОлексійовичСтефанчук.1975' → 'Стефанчук'
    """
    base = compound_id.split(".")[0]  # drop birth-year suffix
    words = CYRILLIC_WORD.findall(base)
    return words[-1] if words else base


def extract_all_words(compound_id: str) -> list[str]:
    """Split compound ID into individual Cyrillic words."""
    base = compound_id.split(".")[0]
    return CYRILLIC_WORD.findall(base)


# ---------------------------------------------------------------------------
# Test cases — add any problematic speaker_ids here
# ---------------------------------------------------------------------------

TEST_IDS = [
    "ДенисЛеонтійовичМалюська.1981",
    "ОленаМошенець.1981",
    "РусланОлексійовичСтефанчук.1975",
    "ГалинаМарківнаВасиленко.1953",
    "МихайлоМусійовичПапієв.1956",
]


# ---------------------------------------------------------------------------
# Lookup strategies
# ---------------------------------------------------------------------------

async def strategy_exact(conn, speaker_id: str) -> dict | None:
    row = await conn.fetchrow(
        "SELECT speaker_id, full_name FROM speakers WHERE speaker_id = $1",
        speaker_id,
    )
    return dict(row) if row else None


async def strategy_ilike_full(conn, compound: str) -> dict | None:
    """Current fallback: search the whole compound (before '.')."""
    base = compound.split(".")[0]
    row = await conn.fetchrow(
        "SELECT speaker_id, full_name FROM speakers "
        "WHERE speaker_id ILIKE '%' || $1 || '%' "
        "   OR full_name ILIKE '%' || $1 || '%' "
        "LIMIT 1",
        base,
    )
    return dict(row) if row else None


async def strategy_surname_only(conn, compound: str) -> dict | None:
    """New: extract surname (last word) and search by it."""
    surname = extract_surname(compound)
    row = await conn.fetchrow(
        "SELECT speaker_id, full_name FROM speakers "
        "WHERE speaker_id ILIKE '%' || $1 || '%' "
        "   OR full_name ILIKE '%' || $1 || '%' "
        "ORDER BY LENGTH(speaker_id) "  # prefer shorter (no extra words) matches
        "LIMIT 1",
        surname,
    )
    return dict(row) if row else None


async def strategy_first_and_surname(conn, compound: str) -> dict | None:
    """
    New best: require speaker_id (or full_name) to contain BOTH the first
    name AND the surname from the compound.
    e.g. 'ОленаМошенець.1981' → ILIKE '%Олена%' AND ILIKE '%Мошенець%'
    """
    words = extract_all_words(compound)
    if not words:
        return None
    first, surname = words[0], words[-1]
    if first == surname:
        # single-word compound — fall back to surname only
        return await strategy_surname_only(conn, compound)
    row = await conn.fetchrow(
        """
        SELECT speaker_id, full_name FROM speakers
        WHERE (speaker_id ILIKE '%' || $1 || '%' AND speaker_id ILIKE '%' || $2 || '%')
           OR (full_name  ILIKE '%' || $1 || '%' AND full_name  ILIKE '%' || $2 || '%')
        ORDER BY LENGTH(speaker_id)
        LIMIT 1
        """,
        first, surname,
    )
    return dict(row) if row else None


# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------

async def main():
    pool = await asyncpg.create_pool(settings.database_url, min_size=1, max_size=3)

    print(f"{'Speaker ID':<45} {'surname':<15} {'exact':^6} {'ilike_full':^12} {'surname_only':^13} {'first+surname':^15}")
    print("-" * 120)

    async with pool.acquire() as conn:
        for sid in TEST_IDS:
            surname = extract_surname(sid)
            exact   = await strategy_exact(conn, sid)
            full    = await strategy_ilike_full(conn, sid)
            sname   = await strategy_surname_only(conn, sid)
            both    = await strategy_first_and_surname(conn, sid)

            def fmt(r):
                return r["full_name"][:22] if r else "✗"

            print(
                f"{sid:<45} {surname:<15} "
                f"{fmt(exact):<24} {fmt(full):<24} {fmt(sname):<24} {fmt(both):<24}"
            )

    print()
    print("Legend:")
    print("  exact         — WHERE speaker_id = $1")
    print("  ilike_full    — current fallback: ILIKE '%<full_compound>%'")
    print("  surname_only  — ILIKE '%<last_word>%'")
    print("  first+surname — ILIKE '%<first_word>%' AND ILIKE '%<last_word>%'  ← proposed fix")

    await pool.close()


if __name__ == "__main__":
    asyncio.run(main())
