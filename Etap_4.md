# Курсовое проектирование. Этап 4. Отладка отдельных модулей программного проекта

**МДК:** 02.02 «Инструментальные средства разработки программного обеспечения»  
**Продолжительность:** 4 часа  
**Основной стек:** C# / .NET 9, Git  
**Форма:** этап курсового проектирования

## 1. Цель

Получить проверяемый результат по теме «Отладка отдельных модулей программного проекта» в рамках курсового проекта «Разработка информационной системы фитнес-центра», документировать его и обеспечить возможность воспроизведения проверок.

## 2. Предварительные условия

- тема курсового проекта согласована с преподавателем;
- создан репозиторий проекта;
- установлены .NET SDK 9.0 или новее и Git;
- исходное состояние проверяется командой `git status`, исходная версия этапа обозначена тегом `v0.3-modules-integration`;
- окончательная реализация находится в каталоге `FitnessClub`.

---

## 3. Выполнение задания по систематической отладке модулей

Рассмотрены два дефекта первоначальной реализации. Условия воспроизведения и наблюдения относятся к версии до исправления; актуальные листинги и регрессионные тесты приведены по окончательной версии приложения.

- **Случай № 1:** `FitnessClub.MembershipModule` — ошибочное разрешение посещения по неактивному абонементу.
- **Случай № 2:** `FitnessClub.VisitModule` — повторная регистрация посещения клиента за один календарный день.

---

### Случай № 1. Отладка модуля `FitnessClub.MembershipModule`

#### 3.1.1. Симптом

В ранней реализации проверка разрешала посещение по абонементу со статусом `Frozen` или строкой `" Blocked "`, если дата входила в срок действия абонемента.

#### 3.1.2. Версия / коммит

Исходная версия этапа интеграции: `main`, тег `v0.3-modules-integration` (по исходному описанию этапа).

#### 3.1.3. Условия воспроизведения

1. В ранней версии создать абонемент со статусом `Frozen` или `" Blocked "`.
2. Вызвать `CheckValidityAsync` с датой внутри срока действия.
3. Сравнить фактический ответ `IsValid = true` с ожидаемым отказом `MEMBERSHIP_BLOCKED`.

В актуальной версии для воспроизведения второго случая некорректная строка статуса подготавливается непосредственно в тестовом репозитории: `CreateMembership` теперь ограничивает множество допустимых статусов.

#### 3.1.4. Минимум две гипотезы

- **Гипотеза 1:** `VisitService` игнорирует отрицательный результат проверки абонемента.
- **Гипотеза 2:** `MembershipService` проверяет только строку `Blocked`, а не наличие разрешённого статуса `Active`, и не нормализует пробелы.

#### 3.1.5. Выбранный инструмент диагностики

Отладчик Visual Studio, точка останова в `MembershipService.CheckValidityAsync`, окна Locals / Watch и журнал `ILogger<MembershipService>`.

#### 3.1.6. Наблюдаемый факт, подтверждающий первопричину

В исходном описании отладки зафиксировано, что сравнение статуса с `Blocked` возвращало `false` для `Frozen` и `" Blocked "`. После этого выполнялась проверка дат и абонемент считался действительным. Причина соответствует гипотезе 2, а не игнорированию результата проверки в модуле посещений.

#### 3.1.7. Исправление

Проверка переведена на разрешающий список: допускается только активный абонемент после нормализации строки статуса. В окончательном [`MembershipService.cs`](FitnessClub/FitnessClub.MembershipModule/MembershipService.cs) проверка выполняется методом `Validate`:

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

Получение записи выполняется через `IFitnessRepository`. При отказе `CheckValidityAsync` журналирует статус, срок и код ошибки. При создании абонемента отдельно проверяется допустимость значения статуса.

#### 3.1.8. Регрессионный тест

В [`FitnessClubTests.cs`](FitnessClub/FitnessClub.Tests/FitnessClubTests.cs) используется поле `private readonly MemoryRepository repository = new();`. Актуальный тест:

```csharp
[Fact]
public async Task MembershipService_WhenStatusIsFrozenOrHasSpaces_ReturnsMembershipBlockedError()
{
    var service = new MembershipService(NullLogger<MembershipService>.Instance, repository);
    var startDate = ClubRules.Today.AddDays(-10);
    var frozen = service.CreateMembership(Guid.NewGuid(), "Годовой", startDate, 365, 25000m, MembershipStatuses.Frozen);
    var blocked = new MembershipDto(Guid.NewGuid(), Guid.NewGuid(), "Месячный", startDate,
        startDate.AddDays(30), 3500m, " Blocked ");
    repository.AddMembership(blocked);
    foreach (var membership in new[] { frozen, blocked })
    {
        var result = await service.CheckValidityAsync(new MembershipCheckRequest(membership.Id, ClubRules.Today));
        Assert.False(result.IsValid);
        Assert.Equal(FitnessErrorCodes.MembershipBlocked, result.ErrorCode);
    }
}
```

Оба варианта должны возвращать `FitnessErrorCodes.MembershipBlocked` и `IsValid = false`. Подготовка записи с пробелами непосредственно в репозитории проверяет устойчивость чтения уже существующих данных.

#### 3.1.9. Вывод, почему симптом отличался от первопричины

Ошибка проявлялась при регистрации визита, но возникала в модуле проверки абонемента. Исправление правила статуса и регрессионный тест позволяют независимо проверить устранение первоначального дефекта.

---

### Случай № 2. Отладка модуля `FitnessClub.VisitModule`

#### 3.2.1. Симптом

При повторной регистрации посещения сотрудником рецепции в течение одного календарного дня в раннем прототипе создавались две записи о визите одного клиента. Внешнее оборудование для регистрации посещений в проекте не используется.

#### 3.2.2. Версия / коммит

Исходная ветка отладки `fix/stage4-debugging`, после исправления первого дефекта (по исходному описанию этапа).

#### 3.2.3. Условия воспроизведения

1. Создать действующий абонемент клиента.
2. Дважды зарегистрировать посещение этого клиента на одну календарную дату, например в 10:00 и 18:30.
3. В раннем прототипе оба запроса завершались успешно. Ожидаемый результат — первая запись сохранена, второй запрос отклонён с `DUPLICATE_VISIT`.

#### 3.2.4. Минимум две гипотезы

- **Гипотеза 1:** при создании визитов повторно используется один и тот же идентификатор.
- **Гипотеза 2:** перед сохранением отсутствует проверка существующего посещения клиента за эту дату.

#### 3.2.5. Выбранный инструмент диагностики

Точки останова в `VisitService.RegisterVisitAsync`, анализ Call Stack, просмотр списка визитов в отладчике первоначального прототипа и журналирование `ILogger<VisitService>`.

#### 3.2.6. Наблюдаемый факт, подтверждающий первопричину

Согласно исходному описанию отладки, при втором запросе в `_visits` уже находилась запись с тем же идентификатором клиента и датой. Новый визит получал новый `Guid`, но без дополнительной проверки добавлялся в список. Таким образом, причина заключалась в отсутствии проверки бизнес-условия, а не в повторении идентификатора.

#### 3.2.7. Исправление

Первоначально проверка дубликатов выполнялась в самом сервисе по сочетанию `CustomerId` и календарной даты. После перехода на репозиторий сохранение и проверки, связанные с хранилищем, выполняются через `IFitnessRepository.AddVisitAsync`. В окончательной версии в `VisitService` больше нет коллекции `_visits`.

Актуальная логика из [`VisitService.cs`](FitnessClub/FitnessClub.VisitModule/VisitService.cs):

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

Отрицательный результат репозитория передаётся вызывающему коду и журналируется. Проверка повторного посещения должна выполняться в операции сохранения, а не только в интерфейсе. Отдельная проверка поведения при конкурентных запросах требует тестов с PostgreSQL.

#### 3.2.8. Регрессионный тест

Оба сервиса получают один `MemoryRepository`. В текущем `FitnessClubTests.cs` используется следующий тест:

```csharp
[Fact]
public async Task VisitIntegration_WhenDuplicateVisitOnSameDay_RejectsSecondVisit()
{
    var membershipService = new MembershipService(NullLogger<MembershipService>.Instance, repository);
    var visitService = new VisitService(membershipService, NullLogger<VisitService>.Instance, repository);
    var customerId = Guid.NewGuid();
    var membership = membershipService.CreateMembership(customerId, "Месячный", ClubRules.Today.AddDays(-10), 30, 3500m);
    var first = await visitService.RegisterVisitAsync(new RegisterVisitRequest(customerId, membership.Id, ClubRules.Today.AddHours(10)));
    var second = await visitService.RegisterVisitAsync(new RegisterVisitRequest(customerId, membership.Id, ClubRules.Today.AddHours(18)));
    Assert.True(first.Success);
    Assert.False(second.Success);
    Assert.Equal(FitnessErrorCodes.DuplicateVisit, second.ErrorCode);
    Assert.Single(visitService.GetVisits());
}
```

Первый визит должен сохраниться, повторный — получить `DUPLICATE_VISIT`, а в тестовом хранилище должна остаться одна запись.

#### 3.2.9. Вывод, почему симптом отличался от первопричины

Повторные записи выглядели как ошибка хранилища или повторная отправка запроса, однако причиной было отсутствие проверки существующего посещения клиента за день. В окончательном приложении проверка связана с операцией репозитория, а регрессионный тест сохранён.

Для повторной проверки обоих дефектов откройте решение в Visual Studio Test Explorer и отфильтруйте тесты по именам `MembershipService_WhenStatusIsFrozenOrHasSpaces` и `VisitIntegration_WhenDuplicateVisitOnSameDay`, затем запустите найденные тесты. Для сценариев с PostgreSQL предварительно запустите `Start-TestDatabase.cmd` и выберите `FitnessClub.runsettings`.

Наличие тестов подтверждается исходным кодом. Результат их повторного выполнения на текущей версии фиксируется после запуска из Test Explorer.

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

Рассмотрены причины двух дефектов, методы диагностики и исправления. В окончательной реализации сохранены соответствующие бизнес-правила и регрессионные тесты; доступ к данным перенесён из сервисов в репозиторий.


---

## Актуализация отладки для итоговой версии

Описанные выше дефекты прототипа сохранены как история отладки, а не как утверждение о текущем состоянии. В итоговой версии дополнительно реализованы и описаны проверки нормализованных телефонов клиентов, пересечения Active/Frozen периодов абонементов, запрета восстановления просроченного/полностью возвращённого абонемента, архивирования клиентов с неистёкшими абонементами, версии записи при отмене посещения и переходах статуса тренировки. SQL-ограничения и триггеры находятся в `FitnessClub/FitnessClub.Persistence/Migrations/008_business_rules.sql`; автоматизированные сценарии перечислены в `docs/testing.md`. Окончательный результат этих тестов должен быть подтверждён полным запуском в Visual Studio Test Explorer с выбранным `FitnessClub.runsettings` и работающей тестовой PostgreSQL.
