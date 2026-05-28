from contextlib import asynccontextmanager

import asyncpg
from fastapi import FastAPI
from fastapi.middleware.cors import CORSMiddleware

from config.settings import settings
from presentation.api.routes.etl import router as etl_router
from presentation.api.routes.query import router as query_router

@asynccontextmanager
async def lifespan(app: FastAPI):
    app.state.db_pool = await asyncpg.create_pool(settings.database_url)
    yield
    await app.state.db_pool.close()


app = FastAPI(title="AskAboutRada API", version="1.0", lifespan=lifespan)

app.add_middleware(
    CORSMiddleware,
    allow_origins=["http://localhost:3000", "http://localhost:8000"],
    allow_methods=["GET", "POST"],
    allow_headers=["Content-Type", "Authorization"],
    allow_credentials=False,
)

app.include_router(etl_router, prefix="/etl", tags=["ETL"])
app.include_router(query_router, prefix='/api', tags=["QUERY"])

@app.get("/health")
def health_check():
    return {"status": "ok"}
