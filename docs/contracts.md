# HTTP API: маршруты, параметры, авторизация и ответы

## 1. Общие правила

Все маршруты `/api/...`, кроме `POST /api/auth/login` и условных маршрутов первоначальной настройки, требуют аутентифицированную cookie-сессию. `/health` открыт. Срок cookie — 8 часов; при выключении сотрудника, изменении пароля или версии учётной записи прежняя сессия становится недействительной при следующей проверке.

Роль `Admin` обязательна для управления тарифами, сотрудниками, статуса клиента, возвратов и аудита. Роль `Reception` не может выполнять эти административные операции. Сводные и периодические отчёты доступны обеим ролям, но финансовые поля заполняются только для Admin, а Reception получает `null`.

Типичный JSON-формат ошибок: `{ "code": "DATA_CONFLICT", "message": "..." }`. Глобальный обработчик преобразует `ArgumentException`/некорректный запрос в 400, отсутствие записи в 404, бизнес-конфликт в 409, временную ошибку БД в 503; прочие ошибки БД — 500. Нормализованный дубликат телефона — 409 `DUPLICATE_CUSTOMER_PHONE`; пересечение абонементов — 409 `MEMBERSHIP_PERIOD_OVERLAP`.

## 2. Здоровье и первоначальная настройка

| Метод | Путь | Доступ | Успех |
|---|---|---|---|
| GET | `/health` | Без авторизации | 200; проверяет БД и schema_migrations |
| POST | `/api/auth/setup/status` | Без cookie, только если включён `FITNESS_LOCAL_ADMIN_SETUP=1` и предъявлен временный токен | 200/401 |
| POST | `/api/auth/setup` | То же условие; токен и новый пароль 12–256 символов | 200/400/401 |
| POST | `/api/auth/login` | Без авторизации; ограничение частоты | 200 + cookie / 401 |
| POST | `/api/auth/logout` | Авторизация | 204 |
| GET | `/api/auth/me` | Авторизация | 200 / 401 |

Первоначальная настройка включается в локальном режиме запуска. Отдельного маршрута `/api/auth/password` в текущем API нет; пароль сотрудника меняется через административное обновление учётной записи.

## 3. Клиенты

| Метод | Путь | Важные параметры/тело | Успех |
|---|---|---|---|
| GET | `/api/customers?q=...` | `q` — строка поиска | 200 |
| GET | `/api/customers/archived?q=...` | `q` необязателен | 200 |
| GET | `/api/customers/{id}` | GUID клиента | 200/404 |
| POST | `/api/customers` | `CreateCustomerRequest`, включая `RequestId` | 201 |
| PUT | `/api/customers/{id}` | Данные клиента, для редактирования нужна актуальная `Version` | 200/404/409 |
| DELETE | `/api/customers/{id}` | Архивирование; нельзя при незавершённых Active/Frozen абонементах | 204/404/409 |
| POST | `/api/customers/{id}/restore` | Восстановление и проверка телефона | 200/404/409 |
| PUT | `/api/customers/{id}/status` | `{ "blocked": true/false }`, Admin | 200/404 |

## 4. Тарифы и абонементы

| Метод | Путь | Доступ/тело | Успех |
|---|---|---|---|
| GET | `/api/tariffs` | Авторизованный сотрудник | 200 |
| GET | `/api/tariffs/{id}` | GUID | 200/404 |
| POST | `/api/tariffs` | `TariffRequest`, Admin | 201 |
| PUT | `/api/tariffs/{id}` | `TariffRequest` + версия, Admin | 200/404/409 |
| GET | `/api/memberships?customerId={guid}` | Фильтр необязателен | 200 |
| GET | `/api/memberships/{id}` | GUID | 200/404 |
| POST | `/api/memberships` | `SellMembershipRequest`: `RequestId`, `CustomerId`, `TariffId`, `StartDate`, подтверждённые условия тарифа | 201 для новой продажи, 200 для идемпотентного повтора |
| POST | `/api/memberships/{id}/cancel` | Отмена | 204/404/409 |
| POST | `/api/memberships/{id}/restore` | Восстановление с проверками срока, возврата, клиента и пересечения | 200/404/409 |
| POST | `/api/memberships/{id}/refunds` | `RefundRequest`: `RequestId`, положительная `Amount`, `Reason`; Admin | 204/400/404/409 |

## 5. Посещения

| Метод | Путь | Тело/параметры | Успех |
|---|---|---|---|
| GET | `/api/visits` | История | 200 |
| GET | `/api/visits/{id}` | GUID | 200/404 |
| POST | `/api/visits` | `RegisterVisitRequest`: `CustomerId`, `MembershipId`, `VisitDate` | 201; 400/404/409 при отказе |
| PUT | `/api/visits/{id}` | Тот же DTO + обязательная `Version` | 200/400/404/409 |
| POST | `/api/visits/{id}/cancel?version={n}` | `version` обязательна | 204/400/404/409 |

Проверки регистрации выполняются сервером и в транзакции БД. `DUPLICATE_VISIT` означает попытку зарегистрировать второе активное посещение клиента в тот же календарный день. Отменённая запись не блокирует новое посещение. При конфликте версии клиент должен перечитать актуальную запись.

## 6. Тренировки

| Метод | Путь | Тело/параметры | Успех |
|---|---|---|---|
| GET | `/api/workouts?customerId={guid}` | `customerId` необязателен; без него возвращается общий список | 200 |
| GET | `/api/workouts/{id}` | GUID | 200/404 |
| POST | `/api/workouts` | `WorkoutRequest`: `CustomerId`, `WorkoutType` (1–100 символов), `ScheduledAt`, `Notes` (до 1000 символов) | 201/400/404/409 |
| PUT | `/api/workouts/{id}` | `WorkoutRequest` + обязательная `Version` | 200/400/404/409 |
| POST | `/api/workouts/{id}/complete?version={n}` | Версия обязательна | 204/400/404/409 |
| POST | `/api/workouts/{id}/cancel?version={n}` | Версия обязательна | 204/400/404/409 |

Создание и редактирование разрешены только для активного и неархивированного клиента, у которого есть собственный абонемент со статусом `Active`, причём календарная дата тренировки должна входить во включительный период `start_date`—`end_date`. Чужой, замороженный, заблокированный или просроченный абонемент не подходит. Проверка повторяется в persistence-слое и триггере PostgreSQL, поэтому её нельзя обойти прямым SQL INSERT/UPDATE. При отсутствии подходящего абонемента API возвращает HTTP 409 `WORKOUT_MEMBERSHIP_REQUIRED`. Редактирование повторно проверяет абонемент на новую дату тренировки. Редактировать и менять состояние можно только у `Scheduled` тренировок. Переход из `Completed`/`Cancelled` повторно запрещён. Все обращения защищены общей авторизацией API.

## 7. Отчёты, сотрудники и аудит

| Метод | Путь | Доступ/параметры | Успех |
|---|---|---|---|
| GET | `/api/reports/summary` | Авторизованный сотрудник | 200; финансовые поля только Admin |
| GET | `/api/reports/period?from=YYYY-MM-DD&to=YYYY-MM-DD` | Обе даты обязательны; будущее не допускается | 200/400 |
| GET | `/api/employees` | Admin | 200 |
| GET | `/api/employees/{id}` | Admin | 200/404 |
| POST | `/api/employees` | `StaffRequest`, Admin | 201 |
| PUT | `/api/employees/{id}` | `StaffRequest`; изменение пароля/Enabled увеличивает версию сессии, Admin | 200/404/409 |
| GET | `/api/audit?before={id}&limit={n}` | Admin; `limit` по умолчанию 50 | 200 |

В актуальном API нет отдельного `PUT /api/employees/{id}/status`: состояние сотрудника изменяется через `PUT /api/employees/{id}` с полем `Enabled`.

## 8. Основные коды ошибок

| HTTP | `code` | Значение |
|---:|---|---|
| 400 | `INVALID_REQUEST` / `INVALID_DATA` | Формат, дата, длина или обязательные поля некорректны |
| 401 | `LOGIN_REQUIRED` / `LOGIN_FAILED` | Нет сессии или неверные учётные данные |
| 403 | `FORBIDDEN` | Роли недостаточно |
| 404 | `NOT_FOUND` / `MEMBERSHIP_NOT_FOUND` | Запись не найдена |
| 409 | `DATA_CONFLICT` | Бизнес-правило, дубликат или устаревшая версия |
| 409 | `DUPLICATE_CUSTOMER_PHONE` | Нормализованный телефон уже используется активной карточкой |
| 409 | `MEMBERSHIP_PERIOD_OVERLAP` | Пересечение Active/Frozen периодов абонемента |
| 409 | `WORKOUT_MEMBERSHIP_REQUIRED` | Нет собственного Active-абонемента, действующего на дату тренировки |
| 409 | `WORKOUT_CUSTOMER_INACTIVE` | Клиент тренировки заблокирован/архивирован при прямой операции с БД |
| 409 | `DUPLICATE_VISIT` | Уже есть активное посещение в этот день |
| 503 | `DATABASE_UNAVAILABLE` | Временная недоступность PostgreSQL |

Для регистрации посещения также возвращаются предметные коды `MEMBERSHIP_EXPIRED`, `MEMBERSHIP_BLOCKED`, `CUSTOMER_BLOCKED`, `FUTURE_VISIT`, `VISIT_BEFORE_BIRTH`, `INVALID_REQUEST`.
