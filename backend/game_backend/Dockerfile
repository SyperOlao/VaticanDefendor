FROM node:24-alpine AS console
WORKDIR /console
COPY shop_console/package*.json ./
RUN npm ci --no-audit --no-fund
COPY shop_console/ ./
RUN npm run build

FROM python:3.12-slim
WORKDIR /app
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY vatican_backend ./vatican_backend
COPY profile-avatars.json ./profile-avatars.json
COPY prestige-example.json ./prestige-example.json
COPY local-run-example.json ./local-run-example.json
COPY alembic ./alembic
COPY alembic.ini .
COPY weapon-catalog.json currency-shop.json ./
COPY progression-example.json .
COPY level-reward-bundle-example.json .
COPY level-reward-effect-example.json .
COPY case-example.json .
COPY media ./media
COPY --from=console /console/dist ./shop_console/dist
USER 65532:65532
HEALTHCHECK --interval=5s --timeout=3s --retries=20 CMD python -c "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8080/health/ready', timeout=2)"
CMD ["python", "-m", "vatican_backend"]
