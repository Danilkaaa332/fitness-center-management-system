# Модули и ответственность компонентов

## 1. Общая структура

Решение содержит девять проектов. Названия модулей в таблице соответствуют реальным `.csproj` и проектам `FitnessClub.sln`.

| Проект | Ответственность | Основные компоненты |
|---|---|---|
| `FitnessClub.Desktop` | WPF-интерфейс и обращение к API | `MainViewModel`, страницы клиентов/абонементов/посещений/тренировок, `ApiClient` |
| `FitnessClub.Api` | HTTP endpoints, авторизация, DI, обработка ошибок | `Program.cs`, `ClubEndpoints`, `WorkoutEndpoints`, `StaffAccess` |
| `FitnessClub.Contracts` | DTO, сервисные интерфейсы, статусы и общие правила | `IFitnessRepository`, `ClubRules`, DTO и коды ошибок |
| `FitnessClub.CustomerModule` | Создание, поиск и изменение клиентов | `CustomerService` |
| `FitnessClub.MembershipModule` | Проверка правил абонемента и валидация посещений | `MembershipService`, `IMembershipValidationService` |
| `FitnessClub.VisitModule` | Проверка и регистрация посещения | `VisitService` |
| `FitnessClub.WorkoutModule` | Создание, изменение, просмотр, завершение и отмена тренировки | `WorkoutService` |
| `FitnessClub.Persistence` | PostgreSQL, SQL migrations, транзакции, отчёты, backup snapshots | `PostgresFitnessRepository`, `DatabaseSetup`, `ReportQueries`, `ClubSnapshot` |
| `FitnessClub.Tests` | Unit, API/DB integration и snapshot tests | `FitnessClubTests`, `CustomerServiceTests`, `ApiDatabaseTests`, `SnapshotTests` |

## 2. Границы и зависимости

- WPF не подключается к базе данных напрямую: он вызывает `FitnessClub.Api` через `ApiClient`.
- API собирает сервисы в DI-контейнере, применяет cookie-аутентификацию и направляет запросы в функциональные сервисы или `PostgresFitnessRepository`.
- Модули зависят от контрактов, а не от WPF.
- `Persistence` реализует `IFitnessRepository`, выполняет SQL в транзакциях и включает SQL-файлы миграций как embedded resources.
- Отдельного `ReportModule` нет: запросы отчётности находятся в `FitnessClub.Persistence/ReportQueries.cs`.
- WorkoutModule — самостоятельный backend-модуль, подключённый в API. Его WPF-представление находится в `FitnessClub.Desktop/Views/WorkoutsView.xaml` и `ViewModels/WorkoutsViewModel.cs`.

## 3. Жизненный цикл тренировки

Состояния: `Scheduled`, `Completed`, `Cancelled`. Создание допускается для существующего, активного и неархивированного клиента, у которого есть собственный абонемент со статусом `Active`, покрывающий календарную дату тренировки включительно (`start_date <= scheduled_at::date <= end_date`). Замороженный, заблокированный, чужой или просроченный абонемент не даёт права на запись. Это правило повторно проверяется в PostgreSQL trigger миграции `009_workout_requires_active_membership.sql`; при редактировании оно проверяется заново для новой даты. Вид тренировки — 1–100 символов; заметка — максимум 1000 символов; время задаётся в формате календарной даты и времени. Редактировать, завершить или отменить можно только `Scheduled` тренировку. Редактирование и смена состояния требуют актуальную `Version`; конфликт версии возвращает HTTP 409.

`WorkoutService` валидирует запрос и делегирует сохранение в `IFitnessRepository`. `WorkoutOperations.cs` блокирует строку клиента при создании/изменении, блокирует строку тренировки при переходе статуса и сохраняет запись в PostgreSQL. Миграция `007_workouts.sql` создаёт таблицу, индексы и аудит, `008_business_rules.sql` дополняет ограничения длины.

## 4. Сервисы предметной области

### CustomerModule

Отвечает за создание, поиск и редактирование профиля. Архивирование и восстановление хранятся в PostgreSQL. Уникальность активной карточки по нормализованному телефону защищается триггером БД, включая прямое обращение к API.

### MembershipModule

Отвечает за проверку действия абонемента в выбранную дату. Расчёт календарного срока вынесен в `ClubRules`. Продажа и изменение финансовых состояний выполняются через repository operations. Триггер БД не допускает пересечения периодов `Active`/`Frozen` одного клиента.

### VisitModule

Проверяет дату, состояние клиента, принадлежность абонемента и срок действия. В БД действует частичный уникальный индекс `ux_visits_customer_day`: для одного клиента может существовать только одно `Registered` посещение в календарный день. Отменённые записи остаются в истории и не блокируют новое активное посещение.

### WorkoutModule

Обслуживает CRUD и смену статуса тренировок. Обязательные проверки выполняются сервисом и повторяются в persistence-слое по данным БД. Версия записи обеспечивает optimistic concurrency.

### Persistence и отчёты

`PostgresFitnessRepository` — фактический адаптер PostgreSQL. SQL-миграции применяются через `DatabaseSetup.Initialize`. `ReportQueries.cs` содержит запросы сводного и периодического отчёта, включая количество завершённых тренировок. `ClubSnapshot.cs` экспортирует/импортирует таблицу `workouts` в snapshot schema 3 и сохраняет обратную совместимость со схемами 1 и 2.
