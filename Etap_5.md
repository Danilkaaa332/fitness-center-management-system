# Курсовое проектирование. Этап 5. Инспекция кода модулей проекта

**МДК:** 02.02 «Инструментальные средства разработки программного обеспечения»  
**Продолжительность:** 4 часа  
**Основной стек:** C# / .NET 9, Git  
**Форма:** этап курсового проектирования

## 1. Цель

Получить проверяемый результат по теме «Инспекция кода модулей проекта» в рамках курсового проекта «Разработка информационной системы фитнес-центра», документировать его и обеспечить возможность воспроизведения проверок.

## 2. Предварительные условия

- тема курсового проекта согласована с преподавателем;
- создан репозиторий проекта;
- установлены .NET SDK 9.0 или новее и Git;
- исходное состояние проверяется командой `git status`, исходная версия обозначена тегом `v0.4-debugging`;
- окончательная реализация находится в каталоге `FitnessClub`.

---

## 3. Выполнение задания по инспекции кода

### 3.1. Исходное состояние и рабочая ветка

В исходном описании этапа использовалась отдельная ветка инспекции `refactor/stage5-code-inspection`. Проверка состояния выполняется командами:

```bash
git status
git log -1 --oneline
```

Первоначальная инспекция охватывала четыре проекта прототипа. Ниже её результаты сопоставлены с окончательной реализацией в каталоге `FitnessClub`.

### 3.2. Проверка модулей по всем 14 критериям инспекции

Область инспекции окончательной версии включает следующие проекты и направления проверки:

| Проект | Ответственность |
|---|---|
| `FitnessClub.Contracts` | Общие DTO, интерфейсы репозитория и проверки абонементов, правила и коды ошибок. |
| `FitnessClub.CustomerModule` | Операции с клиентами. |
| `FitnessClub.MembershipModule` | Создание, получение и проверка абонементов. |
| `FitnessClub.VisitModule` | Регистрация посещений, проверка запросов и получение истории посещений. |
| `FitnessClub.Persistence` | Реализация доступа к данным PostgreSQL. |
| `FitnessClub.Api` | HTTP API, обработка запросов и связывание компонентов. |
| `FitnessClub.WorkoutModule` | Учёт тренировок: создание, редактирование, завершение и отмена. |
| `FitnessClub.Desktop` | Пользовательский интерфейс WPF и обращение к API. |
| `FitnessClub.Tests` | Автоматизированные проверки бизнес-правил и взаимодействия компонентов. |

Для новых компонентов дополнительно учитываются: корректность HTTP-контрактов и обработки ошибок API; разделение UI и серверной логики в Desktop; операции хранения и конкурентный доступ в Persistence; валидация клиентов в CustomerModule. Перечень обозначает область проверки, а не утверждение о полном отсутствии дефектов во всех файлах.

| № | Критерий | Результат сопоставления с текущей реализацией |
|---:|---|---|
| 1 | Понятность имён | В проверенных сервисах имена отражают предметную область, асинхронные методы имеют суффикс Async. |
| 2 | Ответственность классов и методов | Выделены контракты, бизнес-модули, хранилище, HTTP API, интерфейс и тесты. |
| 3 | Направление зависимостей | Сервисы зависят от `IMembershipValidationService` и `IFitnessRepository`, а не от конкретного хранилища. Граф всех ссылок проектов проверяется отдельно. |
| 4 | Дублирование логики | Общие коды и статусы вынесены в константы, календарные правила — в `ClubRules`. |
| 5 | Обработка null | В проверенных сервисах используются `ThrowIfNull` и nullable-типы. Проверки `repository` в конструкторах отсутствуют; см. таблицу замечаний. |
| 6 | Валидация входных данных | Проверяются идентификаторы, срок, стоимость, тип и статус абонемента, дата визита. Дополнительные ограничения реализованы на уровне репозитория. |
| 7 | Обработка исключений | Некорректные аргументы приводят к исключениям; ожидаемые бизнес-отказы представлены типизированными результатами. `MissingRecordException` журналируется и передаётся выше. |
| 8 | CancellationToken | Токен принят методами проверки и регистрации, передаётся в дальнейшие вызовы; синхронное чтение абонемента не следует считать отменяемым после его начала. |
| 9 | Конфигурация и секреты | Локальные настройки и секреты следует проверять по конфигурации API, Docker и `.gitignore`; полное отсутствие секретов отдельной проверкой не подтверждено. |
| 10 | Внешние контракты | `RegisterVisitResult`, `ValidationResult`, DTO с версиями и преобразователи дат обеспечивают типизированное взаимодействие. |
| 11 | Наличие тестов | В исходниках обнаружено 36 методов `[Fact]` (33 в `FitnessClubTests.cs`, 3 в `CustomerServiceTests.cs`) и 18 методов `[PostgresFact]` (17 в `ApiDatabaseTests.cs`, 1 в `SnapshotTests.cs`), всего 54 тестовых метода. Это статический подсчёт исходников, а не результат запуска; интеграционные тесты без `FITNESS_TEST_POSTGRES` получают статус `Skipped` с пояснением. |
| 12 | Мёртвый и закомментированный код | Полное отсутствие неиспользуемого кода требует отдельного анализа всех проектов. |
| 13 | Соответствие `.editorconfig` | Проверяется через `dotnet format --verify-no-changes`. Результат для текущей версии должен быть получен запуском. |
| 14 | Предупреждения компилятора | Проверяются сборкой окончательной версии. Нулевое число предупреждений заранее не утверждается. |

---

### 3.3. Таблица замечаний

| № | Место | Проблема первоначальной версии | Риск | Решение / рекомендация | Статус |
|---:|---|---|---|---|---|
| 1 | `IMembershipValidationService`, `MembershipService`, `VisitService` | Нет токена отмены | Продолжение ненужной операции | Добавлен `CancellationToken`, проверка отмены и передача токена | Исправлено в проверенных методах |
| 2 | Конструкторы и методы сервисов | Нет проверки ссылочных аргументов | Ошибки при null | Добавлен `ThrowIfNull` для запросов, логгеров и валидатора; рекомендуется проверить также аргумент `repository` | Частично исправлено |
| 3 | `MembershipService.CreateMembership` | Нет проверки идентификатора, типа, срока и цены | Некорректные абонементы | Валидация аргументов и допустимых статусов, расчёт срока через `ClubRules` | Исправлено |
| 4 | `VisitService.RegisterVisitAsync`, `Contracts.cs` | Кортеж вместо общего типа результата, нет проверки пустых Guid | Неустойчивый контракт и некорректные запросы | `RegisterVisitResult`, проверка идентификаторов и даты | Исправлено |
| 5 | Коды и статусы в сервисах | Строковые литералы в бизнес-логике | Опечатки в кодах отказов | Общие константы `FitnessErrorCodes`, `MembershipStatuses`, `VisitStatuses` | Исправлено для основных кодов |
| 6 | `_memberships`, `_visits` в ранних сервисах | Изменяемые коллекции в памяти | Гонки и потеря данных при перезапуске | Сервисы используют `IFitnessRepository`, рабочая реализация использует PostgreSQL | Устранено на уровне сервисов; конкурентные операции БД проверяются отдельно |
| 7 | Расчёт срока действия | Первый день не учитывался как день срока | Лишний день действия | `ClubRules.EndDate`, сравнение календарных дат, отдельный тест однодневного абонемента | Исправлено |

Переход на PostgreSQL исключает зависимость рабочих сервисов от внутренних коллекций раннего прототипа, но сам по себе не доказывает отсутствие всех гонок. Для этого нужны проверки транзакций, ограничений базы и параллельных операций.

---

### 3.4. Внесённые исправления в код и обоснование решений

Ниже приведены фрагменты окончательной реализации. Они показывают результат переработки, а не полный текст файлов. Типизированные результаты и константы упрощают согласование контрактов, проверки входных данных уменьшают вероятность позднего обнаружения ошибок, репозиторий отделяет бизнес-правила от хранения.

#### 1. `FitnessClub.Contracts/Contracts.cs`

```csharp
public static class MembershipStatuses
{
    public const string Active = "Active";
    public const string Blocked = "Blocked";
    public const string Frozen = "Frozen";
}

public static class VisitStatuses
{
    public const string Registered = "Registered";
    public const string Cancelled = "Cancelled";
}

public static class FitnessErrorCodes
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string MembershipNotFound = "MEMBERSHIP_NOT_FOUND";
    public const string MembershipBlocked = "MEMBERSHIP_BLOCKED";
    public const string MembershipExpired = "MEMBERSHIP_EXPIRED";
    public const string CustomerBlocked = "CUSTOMER_BLOCKED";
    public const string VisitBeforeBirth = "VISIT_BEFORE_BIRTH";
    public const string FutureVisit = "FUTURE_VISIT";
    public const string DuplicateVisit = "DUPLICATE_VISIT";
}

public record RegisterVisitResult(bool Success, string? ErrorCode = null, VisitDto? Visit = null);

public interface IMembershipValidationService
{
    Task<ValidationResult> CheckValidityAsync(
        MembershipCheckRequest request,
        CancellationToken cancellationToken = default);
}
```

В контракт добавлены ошибки заблокированного клиента, даты посещения ранее рождения и будущего посещения. Полный файл: [`Contracts.cs`](FitnessClub/FitnessClub.Contracts/Contracts.cs).

#### 2. `FitnessClub.MembershipModule/MembershipService.cs`

```csharp
public MembershipService(ILogger<MembershipService> logger, IFitnessRepository repository)
{
    ArgumentNullException.ThrowIfNull(logger);
    _logger = logger;
    _repository = repository;
}
```

В `CreateMembership` проверяются пустой `customerId`, пустой тип, неположительный срок, отрицательная стоимость и статус вне допустимого списка. Актуальный фрагмент сохранения:

```csharp
if (status is not (MembershipStatuses.Active or MembershipStatuses.Blocked or MembershipStatuses.Frozen))
    throw new ArgumentException("Недопустимый статус абонемента.", nameof(status));

var membership = new MembershipDto(
    Guid.NewGuid(), customerId, type.Trim(), startDate.Date,
    ClubRules.EndDate(startDate, durationDays), price, status.Trim());
_repository.AddMembership(membership);
```

Метод проверки получает запись из репозитория, вызывает `Validate` и журналирует результат. Основное правило проверки:

```csharp
private static ValidationResult Validate(MembershipDto? membership, DateTime visitDate)
{
    if (membership is null)
        return new(false, FitnessErrorCodes.MembershipNotFound);

    var normalizedStatus = membership.Status?.Trim() ?? string.Empty;
    if (!string.Equals(normalizedStatus, MembershipStatuses.Active, StringComparison.OrdinalIgnoreCase))
        return new(false, FitnessErrorCodes.MembershipBlocked);

    if (!ClubRules.IsWithinPeriod(membership, visitDate))
        return new(false, FitnessErrorCodes.MembershipExpired);

    return new(true);
}
```

Полный файл: [`MembershipService.cs`](FitnessClub/FitnessClub.MembershipModule/MembershipService.cs).

#### 3. `FitnessClub.VisitModule/VisitService.cs`

```csharp
public VisitService(IMembershipValidationService membershipValidator, ILogger<VisitService> logger, IFitnessRepository repository)
{
    ArgumentNullException.ThrowIfNull(membershipValidator);
    ArgumentNullException.ThrowIfNull(logger);
    _membershipValidator = membershipValidator;
    _logger = logger;
    _repository = repository;
}
```

Метод `RegisterVisitAsync` проверяет запрос и токен отмены, затем вызывает следующую операцию:

```csharp
private async Task<RegisterVisitResult> ValidateAndSaveAsync(RegisterVisitRequest request, CancellationToken cancellationToken)
{
    if (request.CustomerId == Guid.Empty || request.MembershipId == Guid.Empty || request.VisitDate == default)
        return new RegisterVisitResult(false, FitnessErrorCodes.InvalidRequest, null);

    if (request.VisitDate.Date > ClubRules.Today)
        return new RegisterVisitResult(false, FitnessErrorCodes.FutureVisit);

    var validation = await _membershipValidator.CheckValidityAsync(
        new MembershipCheckRequest(request.MembershipId, request.VisitDate),
        cancellationToken);

    if (!validation.IsValid)
        return new RegisterVisitResult(false, validation.ErrorCode, null);

    return await _repository.AddVisitAsync(request, cancellationToken);
}
```

Дубликаты и связанные с состоянием хранилища проверки обрабатываются при сохранении через репозиторий. Успешные операции и отказы журналируются. Полный файл: [`VisitService.cs`](FitnessClub/FitnessClub.VisitModule/VisitService.cs).

#### 4. Тесты в `FitnessClub.Tests/FitnessClubTests.cs`

Для проверки аргументов и отмены операций в классе тестов используется поле `private readonly MemoryRepository repository = new();`. Актуальные тесты:

```csharp
[Fact]
public void CreateMembership_WhenDurationOrPriceIsInvalid_ThrowsArgumentOutOfRangeException()
{
    var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
    var startDate = new DateTime(2026, 10, 1);
    Assert.Throws<ArgumentOutOfRangeException>(() =>
        service.CreateMembership(Guid.NewGuid(), "Месячный", startDate, durationDays: 0, price: 3500m));
    Assert.Throws<ArgumentOutOfRangeException>(() =>
        service.CreateMembership(Guid.NewGuid(), "Месячный", startDate, durationDays: 30, price: -100m));
}

[Fact]
public async Task RegisterVisitAsync_WhenCancellationRequested_ThrowsOperationCanceledException()
{
    var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
    var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);
    using var cts = new CancellationTokenSource();
    cts.Cancel();
    var request = new RegisterVisitRequest(Guid.NewGuid(), Guid.NewGuid(), new DateTime(2026, 10, 15));
    await Assert.ThrowsAsync<OperationCanceledException>(() =>
        visitService.RegisterVisitAsync(request, cts.Token));
}
```

Кроме того, в `FitnessClubTests.cs` присутствуют проверки активного абонемента, несуществующего абонемента, пустых полей посещения, будущей даты посещения, расчёта EndDate, недоступного статуса и тренировок `WorkoutService`. В актуальном исходнике `FitnessClubTests.cs` обнаружено 33 метода `[Fact]`; ещё 3 метода `[Fact]` находятся в `CustomerServiceTests.cs`. Интеграционные методы: 17 `[PostgresFact]` в `ApiDatabaseTests.cs` и 1 в `SnapshotTests.cs`. Всего статически найдено 54 тестовых метода.

Полный файл: [`FitnessClubTests.cs`](FitnessClub/FitnessClub.Tests/FitnessClubTests.cs).

---

### 3.5. Инструментальная проверка и фиксация в Git

В первоначальном отчёте этапа зафиксированы следующие результаты: форматирование соответствовало настройкам, сборка завершилась без ошибок и предупреждений, семь тестов прошли успешно. Эти сведения относятся к прежней версии и не являются результатами проверки окончательного приложения.

Для окончательной версии из корня репозитория на Windows с .NET SDK 9.0 или новее выполняются команды:

```powershell
cd FitnessClub
dotnet format FitnessClub.sln --verify-no-changes
dotnet build FitnessClub.sln
```

Полный набор тестов запускается из Visual Studio Test Explorer: сначала запустите `Start-TestDatabase.cmd`, выберите `FitnessClub.runsettings` в настройках выполнения решения, затем выполните «Запуск всех тестов». После завершения остановите тестовую БД через `Stop-TestDatabase.cmd`.

| Проверка | Критерий успешности | Результат текущей версии |
|---|---|---|
| `dotnet format` | Нет нарушений форматирования | Не подтверждён повторным запуском |
| `dotnet build` | Сборка завершена; ошибки отсутствуют | Не подтверждён повторным запуском |
| Запуск из Visual Studio Test Explorer | Все 54 теста выполнены; ошибок и пропусков нет | Не подтверждён запуском в текущей среде |

После запуска из Visual Studio Test Explorer необходимо зафиксировать фактическое количество пройденных, не пройденных и пропущенных тестов, а также ошибки и предупреждения сборки. Для итоговой приёмки требуется сохранить результаты запуска Test Explorer; статический подсчёт 54 методов не означает, что все тесты успешно прошли.

---

## 4. Контрольные вопросы

1. Какой конкретный результат этапа можно независимо проверить?
2. Какие артефакты были созданы или обновлены?
3. Какими командами или тестами подтверждается результат?
4. Какие интеграционные риски уменьшены?
5. Какие изменения в будущем потребуют обновления артефактов этого этапа?
6. Как по истории Git определить выполненные действия?
7. Какие ошибки были найдены при самопроверке?
8. Что необходимо другому разработчику для повторения результата?

## 5. Вывод

Инспекция ранних модулей позволила выделить общие контракты, добавить валидацию и тесты. В окончательной версии область проверки расширена на все компоненты решения, учтены изменения хранения данных и дополнительные правила регистрации посещений. Результаты инструментальной проверки текущей версии подлежат подтверждению отдельным запуском.


---

## Актуализация результатов инспекции

Финальная версия дополнена модулем тренировок, бизнес-ограничениями PostgreSQL, WPF-разделом «Тренировки», отчётными полями `WorkoutsCompleted` и отдельным тестовым окружением. Точная область и порядок повторной проверки изложены в `docs/testing.md`. Сборка и выполнение тестов на чистой Windows 10/11 не были выполнены в рамках подготовки ZIP; поэтому здесь не приводятся вымышленные значения passed/failed. Проверяемый критерий: в Visual Studio Test Explorer выполнены все 54 теста без ошибок и пропусков, а журналы запуска подтверждают доступность `/health`.


### Дополнительное бизнес-правило записи на тренировку

По результатам уточнения бизнес-правил запись клиента на тренировку разрешена только при наличии у него собственного абонемента со статусом `Active`, период которого включает календарную дату тренировки. Замороженный, заблокированный, просроченный абонемент и абонемент другого клиента не дают права на запись. При редактировании тренировки проверка выполняется повторно для нового клиента и даты. Правило реализовано в `WorkoutOperations.cs` и защищено триггером PostgreSQL из миграции `009_workout_requires_active_membership.sql`; при отсутствии подходящего абонемента API возвращает HTTP 409 `WORKOUT_MEMBERSHIP_REQUIRED`. Проверки добавлены в `FitnessClubTests.cs` и `ApiDatabaseTests.cs`. Фактическое прохождение тестов подтверждается полным запуском в Visual Studio Test Explorer с выбранным `FitnessClub.runsettings` и работающей тестовой PostgreSQL.
