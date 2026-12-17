# SpotMatch

**SpotMatch** — платформа для совместного выбора любых мест (рестораны, свидания, путешествия, активности, жильё и другие подборки) в формате свайпов, работающая одновременно как **Telegram Mini App (TMA)** и **Standalone Web App**.

---

## Основные возможности

- **Доски (`Boards`) и участники:** создание тематических досок с произвольной категорией, приглашение друзей по короткому инвайт-коду (с возможностью ротации кода), роли `Admin` и `Member`, настройка срока действия и архивация.
- **Гибкие правила мэтча:** единогласное согласие (`Unanimous`), простое большинство (`Majority`) или фиксированный порог голосов (`Threshold`).
- **Места (`Spots`), модерация и AI-обогащение:** добавление мест вручную с фото и описанием, опциональная премодерация перед попаданием в колоду, фоновое обогащение карточек через LLM (краткое и подробное описание, теги, ценовой уровень, координаты), мягкий поиск дубликатов и автоматическая оптимизация изображений в WebP без EXIF.
- **Свайпы и Double-Blind голосование:** колода карточек (`Да` / `Нет` / `Возможно`), оптимистичная очередь свайпов с откатом при ошибке и сокрытие голосов других участников до собственного выбора.
- **Мэтчи в реальном времени и Telegram:** мгновенное уведомление участников доски о новом мэтче через SignalR, общий список мэтчей/консенсуса и уведомления через Telegram-бота.
- **Авторизация:** бесшовный вход внутри Telegram Mini App через `initData`, вход через Telegram Login Widget в браузере и dev-авторизация в окружении `Development`.

---

## Архитектура

```mermaid
flowchart LR
    TMA["Telegram Mini App / Web SPA\n(React + TS + TanStack Query + SignalR)"]
    NGX["Nginx Reverse Proxy\n(/api, /hubs, SPA)"]
    API["SpotMatch.Api (.NET 9 Modular Monolith)\nUsers | Boards | Spots | Voting | Telegram"]
    PG[("PostgreSQL 17\nusers | boards | spots | voting | wolverine")]
    RED[("Redis 7\nHybridCache + SignalR Backplane")]
    RMQ[("RabbitMQ 4\nQueues / DLQ")]
    S3[("MinIO / S3 / R2\nWebP 1200px + 400px")]
    WRK["SpotMatch.Enrichment.Worker\n(Stateless AI + NetVips)"]
    LLM["IChatClient\nOllama | OpenAI-compatible | Mock"]

    TMA --> NGX --> API
    API <--> PG
    API <--> RED
    API <--> S3
    API -->|"Transactional Outbox"| RMQ
    RMQ <--> WRK
    WRK <--> LLM
    WRK --> S3
```

- **Гибридный Modular Monolith (`SpotMatch.Api`):** бизнес-модули `Users`, `Boards`, `Spots`, `Voting` и `Telegram` разделены по изолированным схемам PostgreSQL без межсхемных SQL `JOIN` и внешних ключей; интеграционные контракты вынесены в `SpotMatch.Contracts`.
- **Надёжная доставка событий:** WolverineFx + EF Core Transactional Outbox фиксирует бизнес-данные и исходящие сообщения в одной транзакции PostgreSQL, гарантируя доставку задач обогащения и уведомлений через RabbitMQ.
- **Stateless AI Worker (`SpotMatch.Enrichment.Worker`):** не имеет прямого доступа к базе данных, изолирует пользовательский ввод для LLM, проверяет внешние ссылки на фото перед загрузкой и сохраняет готовые WebP-версии (`1200px` и `400px`) через абстракцию `IMediaStorage`.
- **Синхронизированный OpenAPI-клиент:** строгие TypeScript-типы (`src/web/src/api/schema.d.ts`) генерируются из OpenAPI-схемы бэкенда для безопасного взаимодействия фронтенда и API.

---

## Технологический стек

- **Backend:** .NET 9, C# 13, ASP.NET Core Minimal APIs + OpenAPI, Entity Framework Core 9 + Npgsql, ASP.NET Core SignalR, `HybridCache`, `Telegram.Bot`.
- **Очереди и асинхронность:** WolverineFx, RabbitMQ 4, EF Core Transactional Outbox.
- **AI и медиа:** `Microsoft.Extensions.AI` (`IChatClient`: Ollama / OpenAI-совместимые API / Mock), `NetVips` (WebP без EXIF), `AWSSDK.S3` (MinIO / AWS S3 / Cloudflare R2).
- **Хранилища:** PostgreSQL 17, Redis 7, MinIO (S3-совместимое объектное хранилище).
- **Frontend:** React 18, TypeScript (`strict`), Vite 6, Tailwind CSS v4, TanStack Query, `openapi-fetch` + `openapi-typescript`, `@microsoft/signalr`, Telegram WebApp SDK.
- **Инфраструктура и наблюдаемость:** .NET Aspire, OpenTelemetry, Docker Compose, Nginx.
- **Тестирование:** xUnit, Testcontainers (PostgreSQL, Redis, RabbitMQ, MinIO), Vitest + React Testing Library.

---

## Структура репозитория

```text
.
├── src/
│   ├── SpotMatch.Api/                # Modular Monolith API, EF Core миграции, SignalR MatchHub
│   ├── SpotMatch.AppHost/            # .NET Aspire оркестратор для локального запуска
│   ├── SpotMatch.Contracts/          # Контракты интеграционных событий
│   ├── SpotMatch.Enrichment.Worker/  # Воркер AI-обогащения мест и обработки медиа
│   ├── SpotMatch.Media/              # Хранилище IMediaStorage (S3/Local), NetVips и SSRF-проверки
│   ├── SpotMatch.ServiceDefaults/    # Общая конфигурация OpenTelemetry, health checks и resilience
│   └── web/                          # React + TypeScript SPA / Telegram Mini App
├── tests/
│   ├── SpotMatch.UnitTests/          # Модульные тесты (xUnit)
│   └── SpotMatch.IntegrationTests/   # Интеграционные тесты с Testcontainers
├── .env.example                      # Шаблон переменных окружения для Docker Compose
├── docker-compose.yml                # Конфигурация полного стека (PostgreSQL, Redis, RabbitMQ, MinIO, API, Worker, Web)
└── SpotMatch.sln
```

---

## Быстрый старт и тесты

### Вариант 1 — `.NET Aspire` (локальная разработка)
Требования: **.NET 9 SDK**, **Docker Desktop**, **Node.js 20+**.

```bash
cd src/web
npm install
cd ../..
dotnet run --project src/SpotMatch.AppHost
```

Aspire автоматически поднимет PostgreSQL 17, Redis 7, RabbitMQ и MinIO, применит миграции БД и запустит `SpotMatch.Api`, `SpotMatch.Enrichment.Worker` и Vite dev-сервер.

### Вариант 2 — `Docker Compose`
```bash
cp .env.example .env
docker compose up --build -d
```

После запуска веб-приложение доступно по адресу `http://localhost:8080` (или на порту `WEB_PORT` из `.env`).

### Запуск тестов

```bash
# Бэкенд (для SpotMatch.IntegrationTests требуется запущенный Docker)
dotnet test SpotMatch.sln

# Фронтенд
cd src/web
npm test
```
