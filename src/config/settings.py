from pydantic import Field
from pydantic_settings import BaseSettings

class Settings(BaseSettings):
    class Config:
        env_file = '.env'
        env_file_encoding = 'utf-8'
        extra = "ignore"
        
    model: str = Field(..., env='MODEL')
    api_base: str = Field(..., env='API_BASE')
    
    app_env: str = Field(..., env='APP_ENV')
    database_url: str = Field('postgresql://postgres:postgres@localhost:5432/rada_db', env='DATABASE_URL')
    redis_url: str = Field('redis://localhost:6379/0', env='REDIS_URL')
    redis_ttl: int = Field(86400, env='REDIS_TTL')
    
    bot_token: str = Field(..., env='BOT_TOKEN')

    ollama_base_url: str = Field('http://localhost:11434', env='OLLAMA_BASE_URL')
    embed_model_name: str = Field('bge-m3:latest', env='EMBED_MODEL_NAME')
    embed_batch_size: int = Field(100, env='EMBED_BATCH_SIZE')
    embed_request_timeout: float = Field(300.0, env='EMBED_REQUEST_TIMEOUT')

    langchain_tracing_v2: bool = Field(False, env='LANGSMITH_TRACING')
    langchain_api_key: str | None = Field(None, env='LANGSMITH_API_KEY')
    langchain_project: str = Field('askaboutrada', env='LANGSMITH_PROJECT')

settings = Settings()

import os as _os
if settings.langchain_tracing_v2 and settings.langchain_api_key:
    _os.environ.setdefault("LANGCHAIN_TRACING_V2", "true")
    _os.environ.setdefault("LANGSMITH_TRACING", "true")
    _os.environ.setdefault("LANGCHAIN_API_KEY", settings.langchain_api_key)
    _os.environ.setdefault("LANGSMITH_API_KEY", settings.langchain_api_key)
    _os.environ.setdefault("LANGCHAIN_PROJECT", settings.langchain_project)
    _os.environ.setdefault("LANGSMITH_PROJECT", settings.langchain_project)