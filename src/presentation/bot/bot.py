from aiogram import Router, Bot, Dispatcher
from aiogram.types import Message
from aiogram.filters import Command
from config.settings import settings 
from aiogram.client.bot import DefaultBotProperties

router = Router()

@router.message(Command("start"))
async def start_command(message: Message, bot: Bot):
    await bot.send_message(chat_id=message.chat.id, text="Hello! I'm your bot. How can I assist you today?")
    
@router.message(Command("sync"))
async def sync_command(message: Message, bot: Bot):
    await bot.send_message(chat_id=message.chat.id, text="Syncing data... Please wait.")
    await bot.send_message(chat_id=message.chat.id, text="Data synced successfully!")
    
@router.message()
async def handle_message(message: Message, bot: Bot):
    await bot.send_message(chat_id=message.chat.id, text="You said: " + message.text)
    
async def run_bot():
    bot = Bot(
        token=settings.bot_token,
        default=DefaultBotProperties(parse_mode="HTML")
    )
    dp = Dispatcher()
    dp.include_router(router)
    await dp.start_polling(bot, allowed_updates=dp.resolve_used_update_types())