FROM python:3.12-slim
ENV PYTHONUNBUFFERED=1 UV_COMPILE_BYTECODE=1 UV_LINK_MODE=copy
WORKDIR /app
# rasterio's bundled GDAL links against libexpat, which the slim image omits.
RUN apt-get update && apt-get install -y --no-install-recommends libexpat1 \
 && rm -rf /var/lib/apt/lists/* && pip install --no-cache-dir uv
COPY pyproject.toml uv.lock ./
RUN uv sync --frozen --no-dev --no-install-project
COPY src ./src
RUN uv sync --frozen --no-dev \
 && useradd --create-home worker && mkdir /work && chown worker /work
USER worker
CMD ["/app/.venv/bin/forestguard-worker", "run", "--work-dir", "/work"]
