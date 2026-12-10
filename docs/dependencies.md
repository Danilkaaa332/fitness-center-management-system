# Технологический стек и зависимости

## 1. Исполняемая платформа

| Компонент | Фактическое использование | Версия/основание |
|---|---|---|
| .NET SDK / Runtime | Сборка и выполнение API, модулей, тестов | .NET 9; Dockerfile использует `mcr.microsoft.com/dotnet/sdk:9.0` |
| WPF | Windows desktop UI | `net9.0-windows`, `UseWPF=true` |
| ASP.NET Core Minimal API | HTTP API и cookie-аутентификация | `Microsoft.NET.Sdk.Web`, `net9.0` |
| PostgreSQL | Основная реляционная БД | Docker image `postgres:17` |
| Npgsql | Доступ к PostgreSQL, транзакции, миграции | `Npgsql 9.0.4` |
| Docker Compose | Локальная БД/API, автономный запуск и тестовая БД | Compose v2 |
| xUnit | Unit и API/DB integration tests | `xunit 2.9.2`, `xunit.runner.visualstudio 2.8.2` |
| ASP.NET Core TestHost | Запуск API в интеграционных тестах | `Microsoft.AspNetCore.Mvc.Testing 9.0.23` |
| Microsoft.NET.Test.Sdk | Запуск тестов и TRX | `17.12.0` |

Пакет `Microsoft.Extensions.Logging.Abstractions 9.0.0` используется библиотеками контрактов/сервисных модулей, которым нужны типизированные `ILogger<T>`.

## 2. Проекты решения

`FitnessClub.sln` содержит девять проектов. Полный граф и ответственность описаны в [`modules.md`](modules.md); ссылки проектов можно проверить непосредственно в `FitnessClub.sln` и `.csproj`.

- WPF-клиент ссылается на `FitnessClub.Contracts`.
- API ссылается на `Contracts`, `Persistence`, `CustomerModule`, `MembershipModule`, `VisitModule`, `WorkoutModule`.
- Бизнес-модули используют общие контракты; `MembershipModule`, `CustomerModule` и `WorkoutModule` также используют logging abstractions.
- `Persistence` реализует контракты и использует Npgsql.
- `Tests` ссылается на API, контракты, бизнес-модули и использует xUnit/TestHost.

## 3. Внешние зависимости и секреты

В обычном запуске пользователю требуются Docker Desktop/Compose v2 и доступ к сети при первой сборке. Visual Studio, .NET SDK и PostgreSQL на Windows-компьютере конечного пользователя не требуются: Windows-приложения собираются в Docker на основе `Desktop.Dockerfile`, API запускается в контейнере `FitnessClub.Api/Dockerfile`.

Для разработки и тестов нужен .NET SDK 9.0 или новее. Для тестов дополнительно нужен Docker Desktop, который поднимает изолированный PostgreSQL 17 из `compose.test.yaml`.

Секреты не хранятся в исходниках. `.env` исключён из Git; `.env.example` содержит имена переменных и безопасные пустые значения. Автономный `compose.yaml` хранит учётные данные в Docker-томе `copy_credentials`. `compose.shared.yml` хранит TLS PFX в томе `club_tls`.

## 4. Устаревшие варианты

Python, FastAPI и SQLAlchemy рассматривались в раннем проектном варианте, но не являются частью текущей исполняемой системы. Отдельных `FastAPI Host` и `ReportModule` в решении нет. Сервер реализован на ASP.NET Core, отчётность — в `FitnessClub.Persistence/ReportQueries.cs`.
