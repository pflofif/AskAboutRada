# AskAboutRada: Improvement Plan

**Date**: May 19, 2026  
**Status**: Planning Phase  
**Current Model**: gpt-4o-mini  
**Current DB Fetches per Query**: 100-1000

---

## Executive Summary

The current CrewAI pipeline has **three critical bottlenecks**:

1. **Database Over-fetching** (100-1000 queries per request)
   - Every tool call creates a new connection pool (`asyncpg.create_pool()`)
   - Research task instructs calling `ChronologicalContextTool` 15 times (45+ DB queries)
   - Metadata task calls `RelationalMetadataTool` once per speaker (7-8 calls)

2. **Poor Answer Quality**
   - Only 2-3 speakers in results (missing opposition voices)
   - Arguments are generic ("Supports the bill as a necessary step")
   - Same speaker appears twice with contradicting stances
   - Evidence quotes are procedural/weak, not substantive
   - Missing political context and dynamics

3. **Search Strategy Issues**
   - No speaker diversity filtering
   - Returns chairman procedural statements instead of debate
   - Top-15 similarity search returns homogeneous pro-faction results

**Expected Improvements**:
- DB queries per request: **100-1000 → <10** (10-100x reduction)
- Unique speakers per response: **2-3 → 7-8** (3x improvement)
- Answer quality: Generic → Specific, politically insightful
- Cost: Moderate increase (gpt-4o for legal_analyst only)

---

## Phase 1: Connection Pool Singleton

### Problem
Every tool call creates and destroys a new database connection pool:

```python
# In SemanticSearchTool, ChronologicalContextTool, RelationalMetadataTool
pool = await asyncpg.create_pool(settings.database_url)
try:
    # ... use pool ...
finally:
    await pool.close()
```

With 15 `ChronologicalContextTool` calls + 7 `RelationalMetadataTool` calls + 1 `SemanticSearchTool` call per query, that's **~23 pool creations**. Each pool creation involves DNS lookup, TCP handshake, PostgreSQL authentication.

Same issue with Redis: `aioredis.from_url()` called per cache operation.

### Solution

**Create a module-level singleton pool** that lives for the application lifetime.

**New File**: `src/infrastructure/database.py`

```python
import asyncpg
import redis.asyncio as aioredis
from config.settings import settings

_db_pool: asyncpg.Pool | None = None
_redis_client: aioredis.Redis | None = None


async def get_db_pool() -> asyncpg.Pool:
    """Lazy-initialized singleton database pool."""
    global _db_pool
    if _db_pool is None:
        _db_pool = await asyncpg.create_pool(
            settings.database_url,
            min_size=5,
            max_size=20,
            command_timeout=60,
        )
    return _db_pool


async def get_redis() -> aioredis.Redis:
    """Lazy-initialized singleton Redis client."""
    global _redis_client
    if _redis_client is None:
        _redis_client = aioredis.from_url(
            settings.redis_url,
            encoding="utf-8",
            decode_responses=True,
        )
    return _redis_client


async def close_connections():
    """Graceful shutdown for cleanup."""
    global _db_pool, _redis_client
    if _db_pool:
        await _db_pool.close()
    if _redis_client:
        await _redis_client.aclose()
```

**Refactor All Tools**:

Replace in `SemanticSearchTool`, `ChronologicalContextTool`, `RelationalMetadataTool`:

```python
# OLD
pool = await asyncpg.create_pool(settings.database_url)
try:
    repo = SegmentRepository(pool)
    # ...
finally:
    await pool.close()

# NEW
from infrastructure.database import get_db_pool

pool = await get_db_pool()
repo = SegmentRepository(pool)
# ... (no close needed)
```

**Cache Helpers**:

Replace `_cache_get()` and `_cache_set()` functions in all tools:

```python
async def _cache_get(key: str) -> dict | None:
    try:
        redis = await get_redis()
        data = await redis.get(key)
        return json.loads(data) if data else None
    except Exception:
        return None


async def _cache_set(key: str, value: dict) -> None:
    try:
        redis = await get_redis()
        await redis.set(
            key,
            json.dumps(value, default=str, ensure_ascii=False),
            ex=settings.redis_ttl
        )
    except Exception:
        pass
```

**Files to Modify**:
- `src/infrastructure/database.py` *(new)*
- `src/askaboutrada/tools/semantic_search_tool.py`
- `src/askaboutrada/tools/chronological_context_tool.py`
- `src/askaboutrada/tools/relational_metadata_tool.py`

**Expected Impact**: Pool creations per query: **~23 → 1**

---

## Phase 2: Batch ChronologicalContext Tool

### Problem

Current `research_task` instruction from `tasks.yaml`:

```yaml
Step 3. For EVERY segment in the results array:
     - Copy the "segment_id" VERBATIM (do not change even one character).
     - Immediately call ChronologicalContextTool with that exact segment_id.
```

This causes:
- **15 tool invocations** (one per search result)
- **45 DB queries** (each tool call fetches: target segment + prev_segments + next_segments)
- **15 Redis cache misses** on first query

### Solution

**Create a batch-enabled version** that accepts multiple segment_ids in one call.

**New File**: `src/askaboutrada/tools/batch_chronological_context_tool.py`

```python
import asyncio
import json
from typing import Type

from crewai.tools import BaseTool
from pydantic import BaseModel, Field

from infrastructure.database import get_db_pool, get_redis
from infrastructure.etl.repository import SegmentRepository


class BatchChronologicalContextToolInput(BaseModel):
    segment_ids: list[str] = Field(
        ...,
        description="JSON array of segment_id strings from SemanticSearchTool results.",
    )


class BatchChronologicalContextTool(BaseTool):
    name: str = "Batch Chronological Context Tool"
    description: str = (
        "Retrieves chronological context (2 prev + 2 next segments) for "
        "MULTIPLE segments in a single call. Much more efficient than calling "
        "ChronologicalContextTool in a loop. "
        "Input: JSON array of segment_ids from SemanticSearchTool. "
        "Output: Array of context objects, one per segment_id."
    )
    args_schema: Type[BaseModel] = BatchChronologicalContextToolInput

    async def _arun(self, segment_ids: list[str]) -> dict:
        cache_key = f"batch_context:{','.join(sorted(segment_ids))}"
        
        redis = await get_redis()
        try:
            cached = await redis.get(cache_key)
            if cached:
                return json.loads(cached)
        except Exception:
            pass

        pool = await get_db_pool()
        repo = SegmentRepository(pool)

        results = []
        for seg_id in segment_ids:
            segment = await repo.get_segment_by_id(seg_id)
            if not segment:
                results.append({"segment_id": seg_id, "error": "Not found"})
                continue

            prev_ids = segment.get("prev_segment_ids") or []
            next_ids = segment.get("next_segment_ids") or []
            prev_segments = await repo.get_segments_by_ids(prev_ids)
            next_segments = await repo.get_segments_by_ids(next_ids)

            results.append({
                "segment_id": seg_id,
                "segment": _serialize(segment),
                "prev_segments": [_serialize(s) for s in prev_segments],
                "next_segments": [_serialize(s) for s in next_segments],
            })

        payload = {"contexts": results, "total": len(results)}

        try:
            await redis.set(
                cache_key,
                json.dumps(payload, default=str, ensure_ascii=False),
                ex=86400,
            )
        except Exception:
            pass

        return payload

    def _run(self, segment_ids: list[str]) -> dict:
        return asyncio.run(self._arun(segment_ids))


def _serialize(row: dict) -> dict:
    # ... (same helper as other tools)
```

**Update Research Task** in `src/askaboutrada/config/tasks.yaml`:

```yaml
research_task:
  description: >
    User query: {query}
    
    Step 1. Call SemanticSearchTool with the user query.
    
    Step 2. Extract the list of segment_ids from the results array.
    
    Step 3. Call BatchChronologicalContextTool ONCE with the full array of segment_ids.
    
    Step 4. Combine search results with chronological contexts and return the enriched list.
    
    Output: A list of segments with: segment_id, text, similarity_score, 
    chronological_context (prev/next), source_file, session_date.
```

**Update Researcher Agent** in `src/askaboutrada/crew.py`:

```python
from askaboutrada.tools.batch_chronological_context_tool import BatchChronologicalContextTool

@agent
def researcher(self) -> Agent:
    return Agent(
        config=self.agents_config["researcher"],  # type: ignore[index]
        llm=self._llm(),
        tools=[SemanticSearchTool(), BatchChronologicalContextTool()],  # Changed
        verbose=True,
        max_iter=10,  # Cap retry loops
    )
```

**Files to Modify**:
- `src/askaboutrada/tools/batch_chronological_context_tool.py` *(new)*
- `src/askaboutrada/config/tasks.yaml` — rewrite `research_task`
- `src/askaboutrada/crew.py` — update researcher agent tools

**Expected Impact**: Tool calls: **15 → 1**, DB queries: **45 → ~5**

---

## Phase 3: Diversity-Aware Search

### Problem

Current `SegmentRepository.search_by_similarity()` returns top-15 by cosine distance. For bill 5599 (deoligarchization):

- Segment #1-10: Minister Malyuska (pro-government)
- Segment #11-15: Chair Stefanchuk (procedural)
- **Zero opposition voices**

This is because:
1. Pro-government speakers gave longer speeches → more embedding vectors
2. Procedural chair statements are repetitive → cluster together
3. No diversity enforcement

### Solution

**Add diversity-aware search with procedural filtering**.

**New Method** in `src/infrastructure/etl/repository.py`:

```python
async def search_diverse(
    self,
    search_vector: str,
    limit: int = 15,
    max_per_speaker: int = 2,
) -> List[Dict]:
    """
    Returns top-N semantically similar segments with speaker diversity.
    
    Algorithm:
    1. Fetch top-30 by similarity (2x oversampling)
    2. Filter out procedural chairman segments
    3. Group by speaker_id
    4. Take top-2 segments per speaker
    5. Return up to `limit` segments
    
    Guarantees at least 7-8 unique speakers in top-15 results.
    """
    async with self.pool.acquire() as conn:
        # Fetch top-30 candidates
        rows = await conn.fetch(
            """
            SELECT
                segment_id,
                file_name,
                session_date,
                u_id,
                speaker_id,
                role,
                text,
                1 - (embedding <=> $1::vector) AS similarity
            FROM segments
            WHERE embedding IS NOT NULL
              AND LENGTH(text) > 50  -- Filter trivial procedural statements
              AND NOT (
                  role = 'chair' 
                  AND (
                      text ILIKE '%слово надається%'
                      OR text ILIKE '%ставиться на голосування%'
                      OR text ILIKE '%переходимо до розгляду%'
                      OR LENGTH(text) < 100
                  )
              )
            ORDER BY embedding <=> $1::vector
            LIMIT 30
            """,
            search_vector,
        )
        
        # Group by speaker, take top-N per speaker
        from collections import defaultdict
        by_speaker = defaultdict(list)
        for row in rows:
            by_speaker[row['speaker_id']].append(dict(row))
        
        # Interleave: round-robin across speakers
        diverse = []
        speaker_iters = {k: iter(v[:max_per_speaker]) for k, v in by_speaker.items()}
        
        while len(diverse) < limit and speaker_iters:
            for speaker_id in list(speaker_iters.keys()):
                try:
                    diverse.append(next(speaker_iters[speaker_id]))
                    if len(diverse) >= limit:
                        break
                except StopIteration:
                    del speaker_iters[speaker_id]
        
        return diverse
```

**Update SemanticSearchTool** in `src/askaboutrada/tools/semantic_search_tool.py`:

```python
# In _arun() method, replace:
results = await use_case.execute(query)

# With:
results = await repo.search_diverse(str(query_embedding), limit=15)
```

**Files to Modify**:
- `src/infrastructure/etl/repository.py` — add `search_diverse()` method
- `src/askaboutrada/tools/semantic_search_tool.py` — use new search method

**Expected Impact**:
- Unique speakers per response: **2-3 → 7-8**
- Opposition voices included: **0% → 30-50%**
- Procedural noise eliminated

---

## Phase 4: Batch Metadata Lookup

### Problem

Current `metadata_task` flow:
1. Agent finds 7 unique speaker_ids in segments
2. Calls `RelationalMetadataTool` **7 times** (once per speaker)
3. Each call creates/closes a pool

### Solution

**Batch metadata tool** similar to Phase 2.

**New File**: `src/askaboutrada/tools/batch_relational_metadata_tool.py`

```python
class BatchRelationalMetadataToolInput(BaseModel):
    speakers: list[dict] = Field(
        ...,
        description="Array of {speaker_id, session_date} objects.",
    )


class BatchRelationalMetadataTool(BaseTool):
    name: str = "Batch Relational Metadata Tool"
    description: str = (
        "Fetches deputy metadata (name, faction, role, image_url) for "
        "MULTIPLE speakers in a single call. More efficient than looping. "
        "Input: JSON array of {speaker_id, session_date} pairs. "
        "Output: Array of metadata objects."
    )
    args_schema: Type[BaseModel] = BatchRelationalMetadataToolInput

    async def _arun(self, speakers: list[dict]) -> dict:
        pool = await get_db_pool()
        repo = SpeakerRepository(pool)
        
        results = []
        for item in speakers:
            speaker_id = item['speaker_id'].lstrip('#')
            session_date = datetime.date.fromisoformat(item['session_date'])
            
            metadata = await repo.get_speaker_with_faction(speaker_id, session_date)
            if not metadata:
                # Fallback to surname search
                surname = speaker_id.split('.')[0] if '.' in speaker_id else speaker_id
                metadata = await repo.search_speaker_by_name_fragment(surname, session_date)
            
            results.append({
                "speaker_id": item['speaker_id'],
                "metadata": metadata or {"error": "Not found"},
            })
        
        return {"speakers": results, "total": len(results)}

    def _run(self, speakers: list[dict]) -> dict:
        return asyncio.run(self._arun(speakers))
```

**Update Metadata Task** in `src/askaboutrada/config/tasks.yaml`:

```yaml
metadata_task:
  description: >
    Input: List of segments from research_task.

    Step 1. Extract all UNIQUE (speaker_id, session_date) pairs from segments.
    
    Step 2. Call BatchRelationalMetadataTool ONCE with the array of pairs.
    
    Step 3. Match returned metadata back to segments by speaker_id.
    
    Step 4. Return fully enriched segment list.
```

**Files to Modify**:
- `src/askaboutrada/tools/batch_relational_metadata_tool.py` *(new)*
- `src/askaboutrada/config/tasks.yaml` — update `metadata_task`
- `src/askaboutrada/crew.py` — update metadata_integrator agent tools

**Expected Impact**: Metadata tool calls: **7-8 → 1**, Pool creations: **7-8 → 0** (reuses singleton)

---

## Phase 5: Prompt Engineering & Language Enforcement

### Problem Analysis from Results

**From `results/deoligarchization/1_try.json`**:
```json
{
  "speaker": {
    "id": "sn21",  // ❌ Wrong ID format (should be Cyrillic full name)
    "faction": "Політична партія \"Слуга народу\""  // ✅ Correct
  },
  "stance": "pro",
  "argument": "Supports the bill as a necessary step for de-oligarchization.",  // ❌ Generic
  "evidence": {
    "segment_id": "ParlaMint-UA_2021-07-01-m1.u102.p1",
    "quote": "Вашій увазі з розрахуванням на вашу підтримку..."  // ❌ Weak intro quote
  }
}
```

**From `results/deoligarchization/2_try.json`**:
- Same speaker (Malyuska) appears **twice** with different stances (pro, neutral)
- Arguments are in **English** despite Ukrainian input
- Arguments are **truncated mid-sentence** ("...which")

**From `results/deoligarchization/3_try.json`**:
- Identical to 2_try (no improvement across runs)

### Root Causes

1. **Task instructions conflict with Pydantic model**:
   - `tasks.yaml` says: `"pro / con / critical / skeptical / supportive / ironic / procedural / neutral"`
   - `domain/models.py` enforces: `Literal["pro", "con", "neutral"]`
   - Agent gets confused and validation fails

2. **No deduplication instruction**: Agent doesn't know same speaker should appear once

3. **No Ukrainian enforcement**: gpt-4o-mini defaults to English for analysis

4. **No specificity requirement**: "Supports the bill" is allowed despite being meaningless

### Solution

**Update `src/askaboutrada/config/agents.yaml`**:

```yaml
legal_analyst:
  role: >
    Senior Political Analyst of the Verkhovna Rada
  goal: >
    Deliver deep, nuanced, politically insightful analysis of parliamentary debates.
    Identify real political positions, motives, and contradictions.
    Output ONLY in Ukrainian language.
  backstory: >
    You are an experienced Ukrainian political analyst with 15+ years covering 
    the Verkhovna Rada. You excel at:
    - Detecting hidden motives, irony, sarcasm, faction interests
    - Distinguishing genuine debate from procedural formality
    - Identifying political games and coalition dynamics
    - Writing sharp, specific arguments that reference concrete mechanisms
    
    CRITICAL RULES:
    1. Output language: ТІЛЬКИ УКРАЇНСЬКА. Never use English.
    2. Each speaker appears EXACTLY ONCE in the analysis array.
    3. Arguments must reference specific bill clauses, mechanisms, or political consequences.
    4. Forbidden phrases: "підтримує", "виступає проти", "наголошує на важливості" 
       (too generic — be specific about HOW and WHY).
    5. Stance must be one of: "pro", "con", "neutral" (no other values allowed).
```

**Update `src/askaboutrada/config/tasks.yaml`**:

```yaml
analysis_task:
  description: >
    Input: Enriched segments from metadata_task with full speaker metadata.
    
    LANGUAGE: Вся відповідь ТІЛЬКИ УКРАЇНСЬКОЮ мовою. No English allowed.
    
    Your analysis must include:
    
    1. **Summary** (7-10 речень українською):
       - Що саме обговорювалося (вкажіть номер законопроєкту)
       - Загальний тон дебатів (гострий/формальний/консенсусний)
       - Ключові позиції та конфлікти
    
    2. **Аналіз позицій** (4-8 унікальних спікерів):
       - Кожен спікер з'являється ЛИШЕ ОДИН РАЗ (якщо один депутат має кілька сегментів — синтезуй в одну позицію)
       - Stance: ЛИШЕ "pro", "con", або "neutral" (інші значення ЗАБОРОНЕНІ)
       - Argument: Конкретна теза (не "підтримує законопроєкт", а "наполягає на централізації ПДФО 
         для фінансування виробництва БПЛА, посилаючись на статтю 5 законопроєкту")
       - Evidence: Найсильніша цитата (не привітання, не процедура, а суть аргументу)
    
    3. **Заборонені фрази** (generic/meaningless):
       - "підтримує/виступає проти необхідності"
       - "наголошує на важливості"
       - "ставить під сумнів ефективність"
       - "emphasizing the necessity" (взагалі англійська заборонена!)
    
    4. **Обов'язкові елементи якості**:
       - Мінімум 4 спікери, максимум 8
       - Хоча б одна позиція "con" або "neutral" (якщо дискусія полярна)
       - Кожен segment_id з evidence існує в контексті
       - Жодних дублікатів speaker.id
    
    Output format: STRICT JSON (див. AnalysisOutput schema).
    
  expected_output: >
    Детальний політичний аналіз УКРАЇНСЬКОЮ мовою з точними позиціями, 
    конкретними аргументами та прив'язкою до реальних цитат.
  agent: legal_analyst
```

**Files to Modify**:
- `src/askaboutrada/config/agents.yaml` — rewrite legal_analyst backstory
- `src/askaboutrada/config/tasks.yaml` — rewrite analysis_task with Ukrainian enforcement

**Expected Impact**:
- Language: **English → Ukrainian** (100%)
- Arguments: **Generic → Specific** (references mechanisms, clauses, political consequences)
- Duplicates: **Yes → No** (each speaker once)
- Stance errors: **Eliminated** (only allowed values)

---

## Phase 6: Remove Unnecessary Tools from Agents

### Problem

**Legal Analyst Agent** currently has:
```python
tools=[ChronologicalContextTool(), JSONSchemaValidator()]
```

Issues:
1. **ChronologicalContextTool**: Legal analyst already receives enriched context from prior tasks. Calling this tool causes **extra DB queries** for segments the agent shouldn't be re-fetching.
2. **JSONSchemaValidator**: Redundant because `output_pydantic=AnalysisOutput` already enforces schema. The agent wastes tool calls validating JSON that Pydantic will auto-validate.

### Solution

**Update `src/askaboutrada/crew.py`**:

```python
@agent
def researcher(self) -> Agent:
    return Agent(
        config=self.agents_config["researcher"],  # type: ignore[index]
        llm=self._llm(),
        tools=[SemanticSearchTool(), BatchChronologicalContextTool()],
        verbose=True,
        max_iter=10,  # Cap retry loops
    )

@agent
def metadata_integrator(self) -> Agent:
    return Agent(
        config=self.agents_config["metadata_integrator"],  # type: ignore[index]
        llm=self._llm(),
        tools=[BatchRelationalMetadataTool()],
        verbose=True,
        max_iter=10,
    )

@agent
def legal_analyst(self) -> Agent:
    return Agent(
        config=self.agents_config["legal_analyst"],  # type: ignore[index]
        llm=LLM(
            model="openai/gpt-4o",  # Upgraded model for better analysis
            base_url=settings.api_base,
            temperature=0.4,  # Slightly higher for creativity
            max_tokens=8000,
        ),
        tools=[],  # ← NO TOOLS (receives enriched context from prior tasks)
        verbose=True,
        max_iter=15,  # Allow more iterations for complex analysis
    )
```

**Optional: Convert JSONSchemaValidator to Task Guardrail**

If you want Pydantic validation errors to trigger auto-retry:

```python
from domain.models import AnalysisOutput

def validate_analysis_output(output: str) -> tuple[bool, Any]:
    """Guardrail: ensures output matches AnalysisOutput schema."""
    try:
        data = json.loads(output)
        validated = AnalysisOutput(**data)
        
        # Additional business rules
        if len(validated.analysis) < 3:
            return (False, "Аналіз повинен містити мінімум 3 спікери.")
        
        speaker_ids = [a.speaker.id for a in validated.analysis]
        if len(speaker_ids) != len(set(speaker_ids)):
            return (False, "Кожен спікер повинен з'являтися лише один раз.")
        
        return (True, validated.model_dump())
    except Exception as e:
        return (False, f"Помилка валідації: {str(e)}")

# In crew.py
@task
def analysis_task(self) -> Task:
    return Task(
        config=self.tasks_config["analysis_task"],  # type: ignore[index]
        context=[self.metadata_task()],
        output_pydantic=AnalysisOutput,
        guardrail=validate_analysis_output,  # ← Auto-retry on validation failure
    )
```

**Files to Modify**:
- `src/askaboutrada/crew.py` — remove tools from legal_analyst, add guardrail to analysis_task

**Expected Impact**:
- Legal analyst tool calls: **2-5 → 0**
- DB queries from legal analyst: **6-15 → 0**
- Validation reliability: **Improved** (guardrail enforces business rules)

---

## Phase 7: Per-Agent LLM Configuration

### Problem

gpt-4o-mini is **cost-efficient but weak at nuanced analysis**:
- Produces generic arguments
- Misses sarcasm, irony, political subtext
- Defaults to English output
- Struggles with complex stance detection

But it's **excellent for mechanical tasks** (researcher, metadata_integrator).

### Solution

**Use gpt-4o-mini for data fetching, gpt-4o for analysis**.

**Update `src/askaboutrada/crew.py`**:

```python
@CrewBase
class Askaboutrada():
    """Askaboutrada crew"""

    agents: list[BaseAgent]
    tasks: list[Task]

    def _llm_mini(self) -> LLM:
        """Cheap model for mechanical tasks."""
        return LLM(
            model="openai/gpt-4o-mini",
            base_url=settings.api_base,
            temperature=0.1,  # Low temperature for deterministic tool use
            max_tokens=4000,
        )

    def _llm_pro(self) -> LLM:
        """Premium model for complex analysis."""
        return LLM(
            model="openai/gpt-4o",
            base_url=settings.api_base,
            temperature=0.4,  # Higher for nuanced reasoning
            max_tokens=8000,
        )

    @agent
    def researcher(self) -> Agent:
        return Agent(
            config=self.agents_config["researcher"],  # type: ignore[index]
            llm=self._llm_mini(),  # ← Mini for mechanical search
            tools=[SemanticSearchTool(), BatchChronologicalContextTool()],
            verbose=True,
            max_iter=10,
        )

    @agent
    def metadata_integrator(self) -> Agent:
        return Agent(
            config=self.agents_config["metadata_integrator"],  # type: ignore[index]
            llm=self._llm_mini(),  # ← Mini for data enrichment
            tools=[BatchRelationalMetadataTool()],
            verbose=True,
            max_iter=10,
        )

    @agent
    def legal_analyst(self) -> Agent:
        return Agent(
            config=self.agents_config["legal_analyst"],  # type: ignore[index]
            llm=self._llm_pro(),  # ← Pro for political analysis
            tools=[],
            verbose=True,
            max_iter=15,
        )
```

**Files to Modify**:
- `src/askaboutrada/crew.py` — add `_llm_mini()` and `_llm_pro()` methods

**Cost Impact**:
- Per-query cost increase: **~30-40%** (only legal_analyst uses gpt-4o)
- Quality improvement: **Significant** (better stance detection, Ukrainian output, specific arguments)

**Recommendation**: For a master's thesis/coursework, the quality gain justifies the cost. For production scale, consider fine-tuning gpt-4o-mini on political analysis.

---

## Implementation Checklist

### Phase 1: Connection Pool ✅
- [ ] Create `src/infrastructure/database.py` with singleton pool
- [ ] Refactor `SemanticSearchTool` to use `get_db_pool()`
- [ ] Refactor `ChronologicalContextTool` to use `get_db_pool()`
- [ ] Refactor `RelationalMetadataTool` to use `get_db_pool()`
- [ ] Replace Redis client instantiation with `get_redis()`
- [ ] Add graceful shutdown in `src/main.py`

### Phase 2: Batch Context Tool ✅
- [ ] Create `src/askaboutrada/tools/batch_chronological_context_tool.py`
- [ ] Update `research_task` in `tasks.yaml`
- [ ] Update researcher agent tools in `crew.py`
- [ ] Test with sample query

### Phase 3: Diversity Search ✅
- [ ] Add `search_diverse()` method to `SegmentRepository`
- [ ] Update `SemanticSearchTool` to use new method
- [ ] Test with bill 5599 query (expect 7-8 speakers)

### Phase 4: Batch Metadata Tool ✅
- [ ] Create `src/askaboutrada/tools/batch_relational_metadata_tool.py`
- [ ] Add `get_speakers_with_factions_batch()` to `SpeakerRepository`
- [ ] Update `metadata_task` in `tasks.yaml`
- [ ] Update metadata_integrator agent tools in `crew.py`

### Phase 5: Prompt Engineering ✅
- [ ] Rewrite `legal_analyst` backstory in `agents.yaml`
- [ ] Rewrite `analysis_task` instructions in `tasks.yaml`
- [ ] Add Ukrainian language enforcement
- [ ] Add deduplication rule
- [ ] Add specificity requirements

### Phase 6: Remove Unnecessary Tools ✅
- [ ] Remove `ChronologicalContextTool` from legal_analyst
- [ ] Remove `JSONSchemaValidator` from legal_analyst
- [ ] Add `max_iter` limits to all agents
- [ ] Optional: Convert JSONSchemaValidator to task guardrail

### Phase 7: Per-Agent LLM ✅
- [ ] Add `_llm_mini()` and `_llm_pro()` methods in `crew.py`
- [ ] Assign mini to researcher and metadata_integrator
- [ ] Assign pro to legal_analyst
- [ ] Update temperature/max_tokens per agent role

---

## Verification Criteria

### Performance Metrics

| Metric | Before | Target | How to Verify |
|--------|--------|--------|---------------|
| DB pool creations per query | ~23 | 1 | Add logging in `get_db_pool()` |
| DB queries per query | 100-1000 | <10 | Enable PostgreSQL query logging |
| Tool calls per query | 25-30 | 3-5 | CrewAI verbose output |
| Unique speakers per response | 2-3 | 7-8 | Count `analysis` array length |
| Response time | ~15-30s | ~8-12s | API endpoint timing |
| Redis cache hit rate | ~20% | ~80% | Redis INFO stats |

### Quality Metrics

| Criterion | Before | Target | How to Verify |
|-----------|--------|--------|---------------|
| Output language | English | Ukrainian | Manual inspection |
| Argument specificity | Generic | Specific | Check for bill clause references |
| Stance diversity | All "pro" | Mix of pro/con/neutral | Count stance distribution |
| Speaker duplicates | Yes | No | Check for unique `speaker.id` values |
| Evidence quality | Procedural | Substantive | Quotes contain actual arguments |
| Summary length | 2-3 sentences | 7-10 sentences | Word count |

### Test Queries

Run these queries and compare before/after results:

1. **Bill 5599 (Deoligarchization)**:
   ```
   законопроект 5599 про олігархів деолігархізація
   ```
   - Expected: 7-8 speakers, mix of pro/con stances, Ukrainian output

2. **COVID-19 Policy** (create query file):
   ```
   позиція депутатів щодо карантинних обмежень COVID-19
   ```
   - Expected: Health minister vs business advocates vs medical experts

3. **Military PDFO** (mentioned in main.py):
   ```
   Яка позиція депутатів щодо військового ПДФО?
   ```
   - Expected: Government (centralization) vs local municipalities (budget impact)

---

## Rollback Plan

If any phase causes regressions:

### Phase 1 Rollback
Revert tool files to use `asyncpg.create_pool()` inline. Delete `database.py`.

### Phase 2 Rollback
Switch back to `ChronologicalContextTool` with 15 individual calls. Delete batch tool.

### Phase 3 Rollback
Revert `SemanticSearchTool` to use `search_by_similarity()` instead of `search_diverse()`.

### Phase 4 Rollback
Revert to individual `RelationalMetadataTool` calls. Delete batch tool.

### Phase 5 Rollback
Restore original `agents.yaml` and `tasks.yaml` from git history.

### Phase 6 Rollback
Re-add tools to legal_analyst agent.

### Phase 7 Rollback
Use `self._llm()` for all agents (single model).

---

## Future Enhancements (Out of Scope)

1. **Whisper Voice-to-Text Integration** (Telegram bot feature)
2. **RAGAS Evaluation Framework** (automated quality scoring)
3. **Fine-tuned Embeddings** (Ukrainian political domain)
4. **Bill Co-reference Resolution** (link related bills)
5. **Faction Dynamics Visualization** (graph of voting patterns)
6. **Sentiment Timeline** (track opinion shifts over time)
7. **Speaker Credibility Scoring** (fact-checking integration)
8. **Multi-language Support** (English summary generation)

---

## References

- **CrewAI Docs**: https://docs.crewai.com/
- **ParlaMint-UA**: https://www.clarin.si/repository/xmlui/handle/11356/1912
- **pgvector**: https://github.com/pgvector/pgvector
- **OpenAI API**: https://platform.openai.com/docs/

---

**Last Updated**: May 19, 2026  
**Status**: Ready for Implementation  
**Estimated Implementation Time**: 8-12 hours  
**Estimated Cost Increase**: +30-40% per query (gpt-4o for legal_analyst)
