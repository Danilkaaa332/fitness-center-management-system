# Курсовое проектирование. Этап 3. Разработка и интеграция модулей проекта в режиме командной работы

**МДК:** 02.02 «Инструментальные средства разработки программного обеспечения»  
**Продолжительность:** 4 часа  
**Основной стек:** C# / .NET 9, Git  
**Форма:** этап курсового проектирования

## 1. Цель

Получить проверяемый результат по теме «Разработка и интеграция модулей проекта в режиме командной работы» в рамках курсового проекта «Разработка информационной системы фитнес-центра», документировать его и обеспечить возможность воспроизведения проверок.

## 2. Предварительные условия

- тема курсового проекта согласована с преподавателем;
- создан репозиторий проекта;
- установлены .NET SDK 9.0 или новее и Git;
- исходное состояние проверяется командой `git status`;
- окончательная реализация находится в каталоге `FitnessClub`.

---

## 3. Выполнение требований этапа

## 3.1. У каждого модуля есть ясная ответственность

На этапе первоначальной интеграции решение включало Contracts, MembershipModule, VisitModule и Tests. После развития приложения добавились клиент, API, работа с клиентами, PostgreSQL и модуль тренировок. Решение [`FitnessClub.sln`](FitnessClub/FitnessClub.sln) включает девять проектов на платформе .NET 9:

| Проект | Ответственность |
|---|---|
| `FitnessClub.Contracts` | Общие DTO, интерфейсы репозитория и проверки абонементов, правила и коды ошибок. |
| `FitnessClub.CustomerModule` | Операции с клиентами. |
| `FitnessClub.MembershipModule` | Создание, получение и проверка абонементов. |
| `FitnessClub.VisitModule` | Регистрация посещений, проверка запросов и получение истории посещений. |
| `FitnessClub.WorkoutModule` | Создание, редактирование, просмотр, завершение и отмена тренировок. |
| `FitnessClub.Persistence` | Реализация доступа к данным PostgreSQL, миграции, отчёты и снимки данных. |
| `FitnessClub.Api` | HTTP API, обработка запросов и связывание компонентов. |
| `FitnessClub.Desktop` | Пользовательский интерфейс WPF и обращение к API. |
| `FitnessClub.Tests` | Автоматизированные проверки бизнес-правил и взаимодействия компонентов. |

Модули используют общие контракты и получают доступ к данным через `IFitnessRepository`. В рабочей конфигурации данные сохраняются в PostgreSQL, а интерфейс пользователя взаимодействует с серверной частью по HTTP. Тесты могут использовать отдельную реализацию репозитория в памяти.

---

## 3.2. Контракт зафиксирован до окончательного объединения

Изначально между модулями был определён общий интерфейс проверки абонемента. В окончательной реализации контракт дополнен поддержкой версий записей, статусов клиентов, преобразованием дат и отменой операций. Ниже приведены актуальные объявления из [`Contracts.cs`](FitnessClub/FitnessClub.Contracts/Contracts.cs) (фрагменты файла).

```csharp
public record CustomerDto(
    Guid Id,
    string FullName,
    string Phone,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime BirthDate,
    string Status = CustomerStatuses.Active,
    long Version = 1
)
{
    [JsonIgnore] public string StatusText => Status == CustomerStatuses.Blocked ? "Заблокирован" : "Активен";
}

public record MembershipDto(
    Guid Id,
    Guid CustomerId,
    string Type,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime StartDate,
    [property: JsonConverter(typeof(CalendarDateConverter))] DateTime EndDate,
    decimal Price,
    string Status
);

public record RegisterVisitRequest(
    Guid CustomerId,
    Guid MembershipId,
    [property: JsonConverter(typeof(VisitTimeConverter))] DateTime VisitDate,
    long? Version = null
);

public record MembershipCheckRequest(Guid MembershipId, DateTime VisitDate);
public record ValidationResult(bool IsValid, string? ErrorCode = null);

public record VisitDto(
    Guid Id,
    Guid CustomerId,
    Guid MembershipId,
    DateTime VisitDate,
    string Status,
    long Version = 1
);

public record RegisterVisitResult(bool Success, string? ErrorCode = null, VisitDto? Visit = null);

public interface IMembershipValidationService
{
    Task<ValidationResult> CheckValidityAsync(
        MembershipCheckRequest request,
        CancellationToken cancellationToken = default);
}
```

`RegisterVisitResult` содержит признак успешности операции, код отказа и зарегистрированное посещение. Позиционный record допускает деконструкцию в тестах. `CalendarDateConverter` сохраняет календарную дату, а `VisitTimeConverter` учитывает часовой пояс клуба для времени визита. `Version` используется для контроля версии записи.

---

## 3.3. Для интеграционной границы реализован успешный и минимум один отрицательный сценарий

`VisitService` вызывает `IMembershipValidationService.CheckValidityAsync`. При успешной проверке запрос передаётся репозиторию, который выполняет окончательную проверку и сохранение посещения. При отказе запись не создаётся.

| Сценарий | Ожидаемый результат |
|---|---|
| Активный абонемент действует на дату посещения, остальные условия регистрации соблюдены | `Success = true`, визит зарегистрирован |
| Абонемент отсутствует | `MEMBERSHIP_NOT_FOUND` |
| Статус абонемента не Active | `MEMBERSHIP_BLOCKED` |
| Дата вне срока действия | `MEMBERSHIP_EXPIRED` |
| Пустой идентификатор или дата по умолчанию | `INVALID_REQUEST` |
| Дата посещения в будущем | `FUTURE_VISIT` |
| Клиент заблокирован | `CUSTOMER_BLOCKED` |
| Посещение ранее даты рождения | `VISIT_BEFORE_BIRTH` |
| Повторное посещение клиента в тот же календарный день | `DUPLICATE_VISIT` |

### Реализация MembershipService

В текущем [`MembershipService.cs`](FitnessClub/FitnessClub.MembershipModule/MembershipService.cs) абонементы не хранятся во внутреннем словаре сервиса. Конструктор принимает `ILogger<MembershipService>` и `IFitnessRepository`. Создание абонемента проверяет идентификатор, тип, длительность, стоимость и допустимый статус. Для сохранения используется `_repository.AddMembership(membership)`, для чтения — `_repository.GetMembership(request.MembershipId)`.

Фрагмент создания абонемента:

```csharp
var membership = new MembershipDto(
    Guid.NewGuid(), customerId, type.Trim(), startDate.Date,
    ClubRules.EndDate(startDate, durationDays), price, status.Trim());
_repository.AddMembership(membership);
```

Фрагмент проверки абонемента:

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

Метод `CheckValidityAsync` проверяет аргумент и токен отмены, получает абонемент из репозитория, вызывает `Validate` и журналирует результат.

Расчёт срока действия вынесен в [`ClubRules.cs`](FitnessClub/FitnessClub.Contracts/ClubRules.cs). Первый день входит в срок абонемента. После проверки допустимости даты и длительности конечная дата вычисляется следующим выражением:

```csharp
return start.Date.AddDays(days - 1);
```

Например, абонемент на 30 дней с 01.10.2026 действует по 30.10.2026 включительно, а однодневный — только в день начала. `ClubRules.IsWithinPeriod` сравнивает календарные даты с включением обеих границ.

---

## 3.4. Добавлено журналирование с контекстом

В `MembershipService` и `VisitService` используется `ILogger<T>`. В журнал передаются идентификаторы клиента, абонемента и посещения, дата операции, статус абонемента, его срок и код отказа в зависимости от выполняемой операции.

В актуальном [`VisitService.cs`](FitnessClub/FitnessClub.VisitModule/VisitService.cs) конструктор принимает `IMembershipValidationService`, `ILogger<VisitService>` и `IFitnessRepository`. Метод `RegisterVisitAsync` проверяет аргумент и отмену, вызывает `ValidateAndSaveAsync`, журналирует успешную операцию либо отказ. Исключение `MissingRecordException` журналируется с кодом `NOT_FOUND` и передаётся вызывающему коду.

Фрагмент основной логики:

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

Контроль повторного посещения и дополнительные правила, зависящие от данных клиента и состояния хранилища, относятся к операции репозитория. Метод `GetVisits()` возвращает результат `_repository.GetVisits()`, а не внутреннюю коллекцию сервиса.

---

## 3.5. Добавлен минимум один модульный и интеграционный тест

В [`FitnessClubTests.cs`](FitnessClub/FitnessClub.Tests/FitnessClubTests.cs) используется `MemoryRepository`. Это позволяет выполнять проверки сервисов без подключения к рабочей базе PostgreSQL. Оба сервиса в интеграционных тестах получают один и тот же экземпляр репозитория. Проверки ниже являются фрагментами класса `FitnessClubTests`, в котором объявлено поле:

```csharp
private readonly MemoryRepository repository = new();
```
```csharp
[Fact]
public async Task MembershipService_WhenMembershipExpired_ReturnsMembershipExpiredError()
{
    var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
    var startDate = new DateTime(2026, 9, 1);
    var membership = service.CreateMembership(Guid.NewGuid(), "Месячный безлимит", startDate, 30, 3500m);
    var visitDate = new DateTime(2026, 10, 15);
    var result = await service.CheckValidityAsync(new MembershipCheckRequest(membership.Id, visitDate));
    Assert.False(result.IsValid);
    Assert.Equal("MEMBERSHIP_EXPIRED", result.ErrorCode);
}

[Fact]
public async Task VisitIntegration_WhenMembershipIsActive_RegistersVisitSuccessfully()
{
    var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
    var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);
    var customerId = Guid.NewGuid();
    var startDate = ClubRules.Today.AddDays(-20);
    var membership = membershipService.CreateMembership(customerId, "Месячный безлимит", startDate, 30, 3500m);
    var request = new RegisterVisitRequest(customerId, membership.Id, startDate.AddDays(14));
    var (success, errorCode, visit) = await visitService.RegisterVisitAsync(request);
    Assert.True(success);
    Assert.Null(errorCode);
    Assert.NotNull(visit);
    Assert.Single(visitService.GetVisits());
}

[Fact]
public async Task VisitIntegration_WhenMembershipIsBlocked_RejectsVisit()
{
    var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
    var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);
    var customerId = Guid.NewGuid();
    var startDate = ClubRules.Today.AddDays(-20);
    var membership = membershipService.CreateMembership(customerId, "Годовой с бассейном", startDate, 365, 25000m, status: "Blocked");
    var request = new RegisterVisitRequest(customerId, membership.Id, startDate.AddDays(14));
    var (success, errorCode, visit) = await visitService.RegisterVisitAsync(request);
    Assert.False(success);
    Assert.Equal("MEMBERSHIP_BLOCKED", errorCode);
    Assert.Null(visit);
    Assert.Empty(visitService.GetVisits());
}
```

Эти тесты проверяют истёкший абонемент, успешную регистрацию и отказ при заблокированном абонементе. Взаимодействие двух модулей проверяется на тестовом репозитории; это не равнозначно интеграционному тесту с PostgreSQL.

---

## 3.6. После объединения выполняются `dotnet build` и `dotnet test`

Скриншоты первоначального этапа сохранены как исторические результаты сборки и тестирования:

**Результат первоначальной сборки:**

![Результат dotnet build на этапе 3](images/dotnet-build.png)

**Результат первоначального тестирования:**

![Результат dotnet test на этапе 3](images/dotnet-test.png)

Для проверки окончательной версии откройте `FitnessClub.sln` в Visual Studio. Запустите `Start-TestDatabase.cmd`, выберите `FitnessClub.runsettings` в настройках выполнения решения и выполните **Запуск всех тестов** в Test Explorer. После завершения тестов остановите тестовую БД через `Stop-TestDatabase.cmd`.

Исторические скриншоты не подтверждают результат сборки текущей версии. Фактический результат повторного запуска необходимо фиксировать отдельно.

---

## 3.7. Схема потока данных

Первоначальная схема интеграции модулей:

![Схема первоначальной интеграции](images/uml_6.png)

Схема взаимодействия компонентов окончательной версии (упрощённый поток регистрации посещения):

```mermaid
flowchart TD
    U[Сотрудник] --> D[FitnessClub.Desktop]
    D <-->|HTTP / JSON| A[FitnessClub.Api]
    A --> V[FitnessClub.VisitModule]
    V -->|IMembershipValidationService| M[FitnessClub.MembershipModule]
    A --> C[FitnessClub.CustomerModule]
    A --> R[IFitnessRepository]
    V --> R
    M --> R
    C --> R
    R --> P[FitnessClub.Persistence]
    P <-->|SQL| DB[(PostgreSQL)]
```

Контракты, DTO и общие правила из `FitnessClub.Contracts` используются компонентами схемы. Стрелки показывают основные вызовы; некоторые операции API обращаются к репозиторию непосредственно.

---

## 3.8. Найденные интеграционные проблемы и способ их устранения

1. **Конфликт в файле решения `FitnessClub.sln`.** При первоначальной интеграции параллельные ветки `feature/membership-module` и `feature/visit-module` изменяли один файл решения. В исходном отчёте зафиксировано объединение ссылок на проекты в `feature/stage3-integration` и последующая сборка.
2. **Сравнение даты визита с учётом времени суток.** Посещение вечером последнего дня могло ошибочно отклоняться. В финальном коде `ClubRules.IsWithinPeriod` проверяет календарные даты, а `ClubRules.EndDate` включает первый день в срок действия. В тестах предусмотрена отдельная проверка последнего дня и однодневного абонемента.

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

В результате интеграции определены границы ответственности модулей, общий контракт, успешный и отрицательные сценарии. В окончательной версии взаимодействие расширено до клиент-серверной архитектуры с PostgreSQL; проверяемые сценарии сохранены в автоматизированных тестах.


---

## Актуализация итоговой структуры

Таблица текущей версии отражает девять проектов в `FitnessClub.sln`. Отдельный `FitnessClub.WorkoutModule` добавлен после первоначальной интеграции; его HTTP-контракты расположены в `FitnessClub.Api/WorkoutEndpoints.cs`, а WPF-представление — в `FitnessClub.Desktop/Views/WorkoutsView.xaml`. Архитектурные схемы текущего решения обновлены в `images/uml_1.png`–`images/uml_6.png`; редактируемые исходники диаграмм находятся рядом в `.dot` файлах. Скриншоты `dotnet build`/`dotnet test` в основной части отчёта относятся к моменту первоначального этапа и не являются подтверждением текущей версии. Для воспроизводимой финальной проверки используется Visual Studio Test Explorer с `FitnessClub.runsettings`; перед запуском тестов отдельная БД поднимается через `Start-TestDatabase.cmd`.
