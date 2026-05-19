import asyncio
import json
import logging
from concurrent.futures import ThreadPoolExecutor

from aiogram import Router, Bot, Dispatcher
from aiogram.types import Message
from aiogram.filters import Command
from aiogram.client.bot import DefaultBotProperties

from config.settings import settings
from askaboutrada.crew import Askaboutrada
from domain.models import AnalysisOutput

logger = logging.getLogger(__name__)
router = Router()
_executor = ThreadPoolExecutor(max_workers=2)

_STANCE_EMOJI = {"pro": "✅", "con": "❌", "neutral": "⚖️"}


def _run_crew(query: str) -> AnalysisOutput:
    result = Askaboutrada().crew().kickoff(inputs={"query": query})
    if isinstance(result.pydantic, AnalysisOutput):
        return result.pydantic
    raw = result.raw
    if not raw:
        raise ValueError("Crew returned an empty result.")
    text = str(raw).strip()
    if text.startswith("```"):
        text = text.split("\n", 1)[-1].rsplit("```", 1)[0].strip()
    return AnalysisOutput(**json.loads(text))


def _format_analysis(output: AnalysisOutput) -> list[str]:
    """
    Convert AnalysisOutput into Telegram HTML message(s).
    Splits at speaker boundaries to stay under the 4096-char limit.
    """
    ctx = output.document_context

    header_lines = ["📋 <b>Аналіз дебатів Верховної Ради</b>\n"]
    if ctx.bill_id:
        header_lines.append(f"📄 Законопроєкт: <b>{ctx.bill_id}</b>")
    header_lines.append(f"📅 Засідання: {ctx.session_date}")
    conf = output.system_control.confidence_score
    header_lines.append(f"📊 Впевненість аналізу: {conf:.0%}")
    header_lines.append(f"\n<b>📝 Резюме</b>\n{output.summary}")
    header = "\n".join(header_lines)

    speaker_blocks: list[str] = []
    for entry in output.analysis:
        s = entry.speaker
        emoji = _STANCE_EMOJI.get(entry.stance, "⚖️")
        name_tag = f'<a href="{s.image_url}">{s.name}</a>' if s.image_url else s.name
        faction_line = f"\n🏛 <i>{s.faction}</i>" if s.faction else ""
        block = (
            f"{emoji} <b>{name_tag}</b>{faction_line}\n"
            f"💬 {entry.argument}\n"
            f"🔍 <i>«{entry.evidence.quote}»</i>"
        )
        speaker_blocks.append(block)

    separator = "\n\n" + "─" * 24 + "\n"
    messages: list[str] = []
    current = header + separator + "<b>👥 Позиції депутатів</b>"

    for block in speaker_blocks:
        chunk = "\n\n" + block
        if len(current) + len(chunk) > 4000:
            messages.append(current)
            current = block
        else:
            current += chunk

    if current:
        messages.append(current)

    return messages


@router.message(Command("start", "help"))
async def start_command(message: Message):
    await message.answer(
        "👋 <b>Привіт! Я бот для аналізу дебатів Верховної Ради.</b>\n\n"
        "Надішліть ваш запит — і я знайду та проаналізую позиції депутатів "
        "з транскриптів засідань ParlaMint-UA (2019–2023).\n\n"
        "<i>Наприклад: «Яка позиція депутатів щодо деолігархізації?»</i>"
    )


@router.message()
async def handle_message(message: Message):
    if not message.text or not message.text.strip():
        return

    query = message.text.strip()
    status = await message.answer("⏳ Аналізую дебати, зачекайте будь ласка…")

    try:
        loop = asyncio.get_running_loop()
        result: AnalysisOutput = await loop.run_in_executor(_executor, _run_crew, query)
        parts = _format_analysis(result)
        await status.edit_text(parts[0])
        for part in parts[1:]:
            await message.answer(part)
    except Exception as exc:
        logger.exception("Bot crew pipeline failed for query=%r", query)
        await status.edit_text(f"❌ Помилка під час аналізу:\n<code>{exc}</code>")


async def run_bot():
    bot = Bot(
        token=settings.bot_token,
        default=DefaultBotProperties(parse_mode="HTML")
    )
    dp = Dispatcher()
    dp.include_router(router)
    await dp.start_polling(bot, allowed_updates=dp.resolve_used_update_types())