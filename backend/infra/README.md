# Локальная инфраструктура Vatican Defendor

Запустите бэкенд и Unity Dedicated Server одной командой из корня репозитория.

```sh
./backend/infra/up.sh
```

Нужны Docker Compose и Python 3. Для сборки нужен Unity Editor версии из `ProjectSettings/ProjectVersion.txt` с поддержкой Dedicated Server для macOS или Linux. Скрипт ищет Editor в каталоге Unity Hub. Путь можно задать через `VD_UNITY_EDITOR` в `backend/infra/.env` или в окружении.

Команда собирает Dedicated Server при первом запуске, при отсутствии сборки и при изменении содержимого `Assets`, `Packages` или `ProjectSettings`. Сборка выполняется в отдельной копии проекта, поэтому открытый редактор можно оставить запущенным. Копия, готовые артефакты и `build.log` находятся в `backend/.runtime/dedicated-online`. При повторном запуске с теми же исходниками используется готовый артефакт. Для запуска вручную подготовленной сборки можно явно указать `VD_LOCAL_SERVER_EXECUTABLE`. Этот режим пропускает автоматическую сборку.

Скрипт создаёт локальный слот в `backend/infra/.env`, если такого слота ещё нет, поднимает Compose и проверяет HTTP-сервисы. Затем запускает выделенный сервер, который сам регистрируется в бэкенде. Успешный запуск подтверждает свежую регистрацию с выбранной версией контента и протоколом. Локальный сервер слушает `127.0.0.1:7979/udp`. Порт задаётся через `VD_LOCAL_SERVER_PORT`. Повторный вызов переиспользует работающий сервер и существующие секреты. Если собрана новая версия, команда переключает свободный слот на неё. Если сервер занят матчем, повторите запуск после освобождения слота.

Команду можно вызвать по абсолютному пути из любого каталога. Для запуска только бэкенда используйте `./backend/infra/up.sh --backend-only`.

В Docker Desktop стек отображается одной группой **vatican-defendor**, контейнеры — `vatican-defendor-<service>-1`. Фиксированные глобальные `container_name` не используются. `COMPOSE_PROJECT_NAME` меняет имя группы, `VD_DATA_NAMESPACE` — префикс постоянных томов. На текущей машине сохранены `VD_DATA_NAMESPACE=vatican-backend` и `VD_DATA_EXTERNAL=true` (готовые внешние тома), чтобы использовать уже существующие данные после переименования. Не меняйте этот префикс для заполненного стека без переноса данных.

## Состав

- API: `auth`, `game_backend`, `wallet`, `inventory`, `shop`, `rating`, `analytics`.
- Workers: `game_rewards`, `game_rating_results`, `wallet_worker`, `inventory_worker`, `shop_worker`, `rating_worker`, `analytics_worker`.
- PostgreSQL: семь отдельных БД сервисов и отдельная БД метаданных Superset.
- RabbitMQ с management UI, ClickHouse, Silo (S3, совместим с MinIO), Superset и его Redis.
- Caddy gateway — единый Backend URL клиента.
- Одноразовые миграции всех семи сервисов, создание схемы ClickHouse, инициализация S3 bucket и Superset.

При запуске создаются 38 контейнеров: 28 постоянно работающих и 10 одноразовых. Скрипт проверяет успешное завершение `*_migrate`, `analytics_schema`, `shop_media_init`, `superset_init`, затем удаляет эти временные контейнеры. В Docker Desktop остаются только 28 работающих контейнеров. Следующий запуск снова создаёт и выполняет инициализаторы; данные сохраняются. Проверка запуска требует, чтобы каждый worker работал, каждый healthcheck был healthy, а каждый одноразовый контейнер завершился с кодом 0.

Если локальный стенд ещё пуст, команда применяет тестовые настройки энергии и XP из примеров game_backend, а для нового ContentRelease задаёт награду в 1 единицу за уровень церкви. Для матча сервер использует ContentRelease из сборки. Для загрузки контента клиентами с другой версией опубликуйте релиз через API контента.

## Адреса и порты

Все внешние порты привязаны только к `127.0.0.1`, используют диапазон `28xxx` и переопределяются в `.env`. Внутренние порты и DNS сервисов остаются стандартными.

| Сервис | HTTP / Swagger | PostgreSQL | База / пользователь |
| --- | --- | --- | --- |
| game_backend | http://127.0.0.1:28080/docs | 28432 | vatican_game / game |
| auth | http://127.0.0.1:28081/docs | 28433 | vatican_auth / auth |
| wallet | http://127.0.0.1:28082/docs | 28434 | vatican_wallet / wallet |
| inventory | http://127.0.0.1:28083/docs | 28435 | vatican_inventory / inventory |
| inventory_grpc | gRPC 127.0.0.1:28093 | — | использует БД inventory |
| shop | http://127.0.0.1:28084/docs | 28436 | vatican_shop / shop |
| rating | http://127.0.0.1:28085/docs | 28437 | vatican_rating / rating |
| analytics | http://127.0.0.1:28086/docs | 28438 | vatican_analytics_inbox / analytics_inbox |

| Компонент | Адрес / порт | Переменная `.env` |
| --- | --- | --- |
| **Unity Backend URL / gateway** | **http://127.0.0.1:28087** | `VD_GATEWAY_HOST_PORT` |
| Superset | http://127.0.0.1:28088 | `VD_SUPERSET_HOST_PORT` |
| RabbitMQ AMQP | 28672 | `VD_RABBITMQ_HOST_PORT` |
| RabbitMQ management | http://127.0.0.1:28673 | `VD_RABBITMQ_MANAGEMENT_PORT` |
| ClickHouse HTTP | http://127.0.0.1:28123 | `VD_CLICKHOUSE_HTTP_HOST_PORT` |
| ClickHouse native | 28902 | `VD_CLICKHOUSE_NATIVE_HOST_PORT` |
| S3 / MinIO API | http://127.0.0.1:28900 | `VD_SHOP_S3_HOST_PORT` |
| MinIO console | http://127.0.0.1:28901 | `VD_SHOP_S3_CONSOLE_PORT` |

Пароль Superset admin — `VD_SUPERSET_ADMIN_PASSWORD`, доступ к MinIO — `VD_SHOP_S3_ACCESS_KEY` / `VD_SHOP_S3_SECRET_KEY`, RabbitMQ — `VD_RABBITMQ_USER` (по умолчанию `inventory`) / `VD_RABBITMQ_PASSWORD`. Пароли находятся в игнорируемом Git файле `backend/infra/.env`, права файла — 0600.

Gateway направляет `/v1/auth/*` и `/v1/guests` в auth, wallet в wallet, инвентарь/оружие в inventory, магазин/покупки в shop, рейтинг в rating, профиль/энергию/прогрессию/забеги — в game_backend.

### Подключение Unity

В Editor запустите **VaticanDefendor → Network → Play Local Online**. Editor выбирает файл по переменной `VD_BACKEND_ENV`, переданной при запуске процесса, и перечитывает его при каждом входе в Play Mode.

| `VD_BACKEND_ENV` | Файл в корне проекта | Gateway |
| --- | --- | --- |
| `local` или переменная отсутствует | `.env` | `http://127.0.0.1:28087` |
| `sacura` | `.env.sacura` | `https://sacura-test.duckdns.org` |

`./backend/infra/up.sh` создаёт локальный `.env` при первом запуске. Для запуска Editor или сборки из терминала можно также передать параметры из нужного файла напрямую.

```sh
set -a
. ./.env.sacura
set +a
# Запустите процесс Unity или клиентскую сборку из этой оболочки.
```

Приоритет адреса при запуске: `-vdBackendUrl`, затем `VD_BACKEND_URL` из окружения процесса, выбранный env-файл в Editor и ресурс `NetworkDeployment`. Для loopback HTTP требуется `VD_INSECURE_LOCAL_BACKEND=true` или `-vdInsecureLocalBackend`. DTLS-сертификат Sacura проверяется по публичному CA в `NetworkDeployment`; при запуске более ранней сборки с Sacura нужен PEM этого CA через `VD_DTLS_CA_FILE`.

Для внешнего развёртывания предусмотрен отдельный [запуск Dedicated Server через Docker и DTLS](../unity_dedicated_server/README.md).

Silo хранит S3-данные в постоянном томе. Инициализатор `shop_media_init` создаёт бакет `vatican-shop-media`, открывает публичное чтение для `shop/items/*` и `avatars/*`, загружает PNG из `media/avatars/`; анонимная запись/listing закрыты. Внутренний endpoint — `http://shop-s3:9000`, клиентский media URL по умолчанию строится из `VD_SHOP_S3_HOST_PORT` и `VD_SHOP_S3_BUCKET`; явный `VD_SHOP_MEDIA_BASE_URL` имеет приоритет.

Superset включает восемь тематических дашбордов и read-only доступ к ClickHouse. Подробности: [superset/README.ru.md](superset/README.ru.md), [PERFORMANCE.ru.md](../docs/infra/superset/PERFORMANCE.ru.md), [DEMO.ru.md](../docs/infra/superset/DEMO.ru.md).

## Управление

Доставка wallet ledger требует wallet `0001_wallet_initial` и analytics `0001_analytics_inbox`. Сначала обновите analytics API/worker и выполните analytics_migrate/analytics_schema, затем wallet_migrate и wallet/wallet_worker. Исторические операции ставятся в outbox без изменения балансов. Wallet не ждёт доступности аналитики при изменении денег; worker подтверждает событие после проекции ClickHouse. Повторы REVIEW и контракт описаны в [wallet/README.md](../wallet/README.md).

Из корня репозитория:

```sh
./backend/infra/up.sh check   # Проверка HTTP и регистрации Dedicated Server.
./backend/infra/up.sh status  # Контейнеры текущего стека и PID Dedicated Server.
./backend/infra/up.sh logs
./backend/infra/up.sh down    # Остановка сервера и Compose с сохранением томов.
tail -f backend/.runtime/dedicated-online/server.log
```

Эквивалентный ручной запуск после создания `.env`, из `backend/infra`:

```sh
docker compose up -d --build --wait --wait-timeout 600
docker compose ps -a
docker compose logs -f game_backend game_rewards shop_worker

# Повторная миграция / создание auth администратора.
docker compose run --rm game_migrate
docker compose exec auth python -m vatican_auth.cli.bootstrap_admin --login ваш_логин
```

Все сервисы определены непосредственно в единственном основном `backend/infra/compose.yaml`. Старые фрагменты и совместимые точки входа в каталогах отдельных сервисов удалены. Для запуска одной подсистемы укажите сервис в основном Compose, например `docker compose up -d rabbitmq`. `compose.online.yaml` — отдельный необязательный HTTPS overlay, используемый только при внешнем развёртывании. Не нужно перечислять несколько Compose-файлов или запускать workers вручную. При обновлении существующей старой игровой схемы используйте порядок переноса из README game_backend; данные и очереди не удаляйте.

Для игрового старта после миграций опубликуйте параметры энергии командой `vatican_backend.cli.configure_energy` (пример в README game_backend) и задайте её ID в `VD_ENERGY_RULESET_ID` локального `.env`. Настройка `VD_ASSIGNMENT_LEASE_SECONDS` задаёт срок первого ACK; очистку неподтверждённых назначений выполняет `game_rewards`.

Для получения подарков нужны текущие head game_backend/wallet и начальная полная схема inventory (`0001_inventory_initial`). Валюту и предметы доставляет `game_rewards`; ENERGY и EFFECT применяются локально при получении подарка. После REVIEW оператор повторяет отдельные сообщения через `vatican_backend.cli.replay_rewards <message_uuid>`. Команды публикации наборов и контракт API приведены в README game_backend.

Для кейсов те же API и game_rewards доставляют `case.consume` в inventory, `case.payment` в wallet и `case.reward` владельцам наград. После подтверждения списания worker сохраняет розыгрыш/гарант и продолжает выдачу. Публикация: `python -m vatican_backend.cli.publish_case --file case-example.json` после публикации наборов и правил.

Доставка рейтинга через RabbitMQ требует game_backend `0001_initial` и rating `0001_rating_initial`. Общий environment game_backend/game_rewards содержит VD_RATING_URL=http://rating:8080 и VD_RATING_BOARD_CODE (по умолчанию run-xp). Рейтинг доставляет тот же game_rewards через outbox; обязательного ожидания rating при старте игры нет. Состояние доступно отдельно в ratingStatus/rating; после REVIEW используйте replay_rewards с rating.messageId. Начальная миграция rating создаёт полную схему и доску run-xp; для перехода со старых ревизий локальную БД rating нужно пересоздать.

Аналитика после забега: задайте отдельный VD_ANALYTICS_INBOX_DB_PASSWORD; analytics_db хранит только inbox/aliases, отдельно от игровых данных и ClickHouse. analytics_migrate применяет `0001_analytics_inbox`, analytics_schema создаёт отсутствующие ClickHouse-таблицы, analytics принимает HTTP, analytics_worker записывает факты. Game environment содержит VD_ANALYTICS_URL=http://analytics:8080. API на порту VD_ANALYTICS_HOST_PORT (по умолчанию 28086). Health API проверяет durable inbox, поэтому временная недоступность ClickHouse не мешает приёму. Событие подтверждается game worker только после полной проекции; 202 означает PENDING, а не окончательное подтверждение. При REVIEW внутри analytics используйте replay_events <runId>, а после REVIEW game worker — replay_rewards <messageId>. Никакие прежние тома для запуска удалять не нужно.

Аналитика подарков/кейсов требует analytics `0001_analytics_inbox` и init_db для fact_case_settlements. Сначала остановите/обновите analytics API и analytics_worker, примените migrate/init_db и запустите их, затем обновите game_backend/game_rewards. Прежние run источники/receipts сохраняются. Для REVIEW подарка/кейса аналитический replay_events принимает --event-name level-gift.analytics / case.analytics и UUID операции; игровой replay_rewards использует analytics.messageId. Удаление томов не требуется.

Аналитика подтверждённых покупок shop требует analytics `0001_analytics_inbox`, init_db для `fact_shop_purchases` и миграции shop `0001_shop_initial` (и последующие). Сначала обновите analytics schema/API/worker, затем shop schema/API/shop_worker. Shop environment уже содержит VD_ANALYTICS_URL=http://analytics:8080. Shop worker отправляет только завершённые покупки, независимо от их бизнес-обработки; analyticsStatus не блокирует Completed. При REVIEW: analytics replay_events <purchaseId> --event-name shop.purchase.analytics, затем при необходимости shop replay_analytics <accountId> <operationId>. Эти команды не списывают валюту и не выдают предметы. Старые чеки/тома сохраняются; исторического backfill нет.

RabbitMQ inventory: задайте отдельный `VD_RABBITMQ_PASSWORD` (и при необходимости VD_RABBITMQ_USER/VHOST) из `.env.example`. Общий Compose добавляет `rabbitmq` с собственным томом и `inventory_worker`; AMQP — 127.0.0.1:28672, management — 127.0.0.1:28673. Inventory использует единую начальную схему `0001_inventory_initial`; прежнюю dev-базу после свёртки миграций нужно пересоздать. RabbitMQ общий с другими сервисами: при очистке inventory не удаляйте общий том или exchanges. Из этого каталога:

```sh
docker compose up -d --build rabbitmq inventory_migrate inventory inventory_worker
docker compose logs -f inventory_worker
```

Для отдельного запуска брокера из `backend/infra`: `docker compose up -d rabbitmq`. Worker принимает команды и публикует сохранённые результаты/dead-letter; кратковременные сбои повторяет сам, после REVIEW используйте inventory CLI replay_broker. Контракт, настройки внешнего AMQP и правила повторов — в [inventory/RABBITMQ.ru.md](../docs/inventory/RABBITMQ.ru.md). Game/shop workers продолжают текущую HTTP-доставку.

Рейтинг по умолчанию использует `VD_RATING_TRANSPORT=rabbitmq`: `game_rewards` публикует transactional outbox с publisher confirms, `rating_worker` сохраняет inbox/применяет XP и отправляет результат, `game_rating_results` подтверждает его в игровой БД. Общий `rabbitmq` из compose.yaml используется вместе с inventory; routing key рейтинга — `rating`, очереди — `vatican.rating.commands/results/dead`. Для существующего прямого API можно явно выбрать `http`. Workers зависят только от миграций своей БД и восстанавливают соединение с брокером самостоятельно; недоступность одного получателя не блокирует запуск доставки другим. Публикация ещё не означает COMPLETED: нужен проверенный APPLIED-результат. Порядок повторов/REVIEW и CLI redrive — в ../rating/README.md.

Постоянные улучшения включаются отдельно от запуска стека: опубликуйте конфигурацию через `vatican_backend.cli.configure_prestige`, задайте VD_PRESTIGE_RULESET_ID в `.env` и обновите API/game_rewards. Этот параметр передаётся общей средой обоим процессам; wallet должен быть обновлён с consumer `prestige-upgrade.payment`. Для игроков с бонусами требуется отдельная обновлённая Unity dedicated-сборка, объявляющая prestigeSchemaVersion=1; стек не собирает Unity автоматически. Настройка, API и восстановление после REVIEW описаны в game_backend/README.md.

Межсервисные транспорты по умолчанию: auth и чтения inventory/wallet — gRPC; команды wallet/inventory/rating — RabbitMQ. `wallet_commands` обрабатывает финансовые команды, `wallet_grpc` отдаёт их результаты внутри сети Compose. Никаких дополнительных процессов вручную поднимать не нужно. Аудит и причины выбора HTTP для контента/аналитики — `backend/docs/INTERSERVICE_AUDIT.ru.md`.

Общий указатель API, авторизация и примеры первых запросов: [SWAGGER.ru.md](../docs/SWAGGER.ru.md).


## Production на Sacura

### Нагрузка ClickHouse и сетевые откаты

На Sacura четыре игровых процесса делят четыре виртуальных ядра с аналитикой. 23 декабря 2026 года в ClickHouse одновременно шли 12–16 фоновых слияний системных журналов. Один `system.trace_log` занимал 26,86 ГиБ. В это время сервер пропускал сроки отправки снимков, а Android регистрировал крупные коррекции сетевого тика.

Для Sacura файл `compose.sacura.yaml` ограничивает ClickHouse до 0,65 ядра с относительным весом 256 и подключает [производственную конфигурацию](superset/clickhouse-sacura.xml). Она ограничивает пул слияний двумя потоками и отключает запись шести подробных системных журналов. Существующие таблицы, история, игровые события и журнал запросов сохраняются. Локальная конфигурация не меняется. На текущем сервере дополнительный Compose-файл находится в `/opt/vatican-defendor/updates/20261223-load/analytics.json`. До перехода на новый релиз сохраняйте его при пересоздании ClickHouse.

После перезапуска проверяйте `system.merges`, поступление событий в `vatican_analytics.raw_game_events` и время тиков Unity во время матча. Ручная приостановка слияний старых журналов действует до перезапуска. Ограничения CPU и пула остаются. В контрольных забегах на Galaxy A55 частота симуляции оставалась 60 Гц, частота отправки снимков 30 Гц. До изменения клиент зарегистрировал 30 крупных откатов за один матч, после изменения ни одного за два матча. Одновременная игра на четырёх устройствах не проверялась.

### Android-выпуск 23 декабря 2026 года

Активный выделенный сервер использует `vatican-dedicated-server:20261223-protocol21-875b730`, JoinProtocol 21 и прежний ContentRelease `sha256-c67f77fb1d2ae32ceff8c7811cf039130a70c4628e149623dfa58684b6f5596c`. Android 0.3.0 (7) собран из текущей ревизии `875b730` с дополнительной передачей версии протокола при назначении. Backend сверяет указанную клиентом версию до списания энергии. `game_backend`, `game_rewards` и `game_rating_results` используют образ `vatican-game:20261223-android21`.

Backend принимает и восстанавливает схемы чекпойнтов 4–8. На физическом Galaxy A55 проверены авторизация, DTLS-вход в матч, сохранение схемы 8 и подтверждение результата через HTTP 200. В прогоне обнаружены отдельные коррекции сетевого предсказания, поэтому отсутствие сетевых замечаний этим выпуском не заявляется.

По прямому разрешению пользователя браузерные маршруты отключены. Старые браузерные артефакты и постоянные тома сохранены. До переключения свободного слота сохранены дамп игровой БД, состояние контейнеров и Caddy в закрытом каталоге `/opt/vatican-defendor/updates/20261223-android21/Before`. Пароли SSH и игровых сервисов не менялись.

Обновление выполнено зарегистрированным `Tools/ReleaseSacuraAndroid.py`. Активные дополнительные Compose-файлы находятся в `/opt/vatican-defendor/updates/20261223-android21`. При ручном обслуживании необходимо сохранить всю последовательность Compose-файлов из меток работающих контейнеров. Команды и образы протокола 18 в исторических разделах ниже не являются актуальным способом обновления этого выпуска. Коммит и push не выполнялись.

- Публичные API и медиа доступны по `https://sacura-test.duckdns.org`. Проверка готовности — `/health/ready`. Общий Caddy использует правила из `Caddyfile.sacura`. Dedicated Server доступен по DTLS на `7979/udp`. Служебные HTTP-порты и базы доступны через loopback сервера.
- GitHub Actions запускает проверки на push и pull request, а после успешного прогона для `main` выкладывает проверенный SHA в окружение `production`. Повтор возможен через **Run workflow** для `main`. Для подключения используются секреты `SACURA_SSH_KEY` и `SACURA_SSH_HOST_KEY`. SSH-ключ запускает только `/usr/local/sbin/vatican-sacura-deploy` из `deploy-sacura.sh`.
- [Superset на Sacura](https://sacura-test.duckdns.org/analytics/) доступен после входа. [Настройки аналитики](superset/README.ru.md)
- Настройки и пароли Docker-бэкенда лежат на сервере в `/etc/vatican-defendor/backend.env`. Compose использует проект и тома `vatican-prod`. Скрипт проверяет миграции, состояние контейнеров, HTTPS readiness и загрузку аватара. Симлинк `/opt/vatican-defendor/current` указывает на последний проверенный релиз.
- Linux-сборка Unity хранится в `/opt/vatican-defendor/dedicated`. Её обновляют отдельной сборкой из Unity 6000.6.6f1 по [инструкции Dedicated Server](../unity_dedicated_server/README.md). При обновлении контента публикуют новый ContentRelease и правила прогрессии, затем меняют закреплённый ID в `/etc/vatican-defendor/dedicated.env` и обновляют контейнер в свободном слоте.

```sh
cd /opt/vatican-defendor/dedicated
docker compose --env-file /etc/vatican-defendor/dedicated.env -p vatican-dedicated-prod \
  -f compose.yaml -f compose.sacura.yaml up -d --build
```

### Магазин и престиж на Sacura, 23 декабря 2026 года

В пустой каталог PostgreSQL опубликованы шесть предложений из `backend/shop/shop-catalog.json`. Иллюстрации загружены в S3 по ключам из `media/generated/manifest.json`. Для аудита этой разовой загрузки использован UUIDv5 с пространством URL и именем `urn:vatican-defendor:sacura:deployment:20261223-arsenal`. При штатном обновлении повторная загрузка не нужна.

Конфигурация `prestige-v1` из `prestige-example.json` опубликована через `configure_prestige`. В `/etc/vatican-defendor/backend.env` для `game_backend` и `game_rewards` задано `VD_PRESTIGE_RULESET_ID=prestige-v1`. При проверке через гостевой профиль `/v1/shop` вернул шесть доступных товаров, а `/v1/prestige-upgrades` — восемь улучшений по пять уровней.

До выпуска образа с обновлённой папкой `backend/game_backend/media` при ручном обновлении этих двух сервисов к основным Compose-файлам после `20261218-protocol18/backend-image.yaml` добавлять по порядку:

```sh
-f /opt/vatican-defendor/updates/20261218-browser/backend-image.yaml \
-f /opt/vatican-defendor/updates/20261223-arsenal/arsenal.yaml \
-f /opt/vatican-defendor/updates/20261223-android21/backend-image.yaml \
-f /opt/vatican-defendor/updates/20261223-currency-shop/currency.yaml
```

Первый файл сохраняет настройки подключения. Второй монтирует иконки оружия в `/app/media` только для чтения. После перехода на образ с новыми иконками убрать это монтирование, чтобы последующие обновления изображений брались из образа.

Третий файл подключает версию Android с протоколом 21. Четвёртый обновляет только `game_backend` и `game_rewards` до `vatican-game:20261223-android21-currency` и передаёт `VD_TEST_GEM_ACCOUNTS` из `/etc/vatican-defendor/backend.env`. Для следующих выпусков включите [магазин валюты](../game_backend/README.md#магазин-валюты) в основной образ и Compose перед снятием этого переопределения. Если версия магазина отсутствует в Git-релизе, обычное развёртывание из него вернёт 404 на `GET /v1/currency-shop`.

Для [панели магазина](https://sacura-test.duckdns.org/v1/shop-console/) сохраните действующий список файлов из метки `com.docker.compose.project.config_files` контейнера `game_backend`, включая текущую конфигурацию пула воркеров. После конфигурации магазина подключите `-f /opt/vatican-defendor/updates/20261223-shop-console/console.yaml`. Он задаёт образ `vatican-game:20261223-android21-shop-console` для `game_backend` и `game_rewards`. Перед снятием переопределения проверьте, что новый образ содержит сборку React и читает последнюю опубликованную версию из PostgreSQL. Прежний образ использует только базовую конфигурацию.

Для управления оружием и всеми улучшениями престижа после `console.yaml` используется `-f /opt/vatican-defendor/updates/20261223-shop-prestige/prestige.yaml`. Образ `vatican-game:20261223-android21-shop-prestige` сохраняет настройки протокола 21. До замены этого образа убедитесь, что новый выпуск поддерживает `/v1/shop-console/prestige`, читает опубликованные версии и фиксирует награду при старте забега. Устаревший образ не увидит новые настройки. Сервис shop уже предоставляет API товаров, обновлять его для панели не требуется.

Для редактирования характеристик оружия после `prestige.yaml` используется `-f /opt/vatican-defendor/updates/20261223-weapon-stats/weapons.yaml`. Он задаёт `vatican-game:20261223-android21-weapon-stats` для `game_backend` и `game_rewards` и `vatican-inventory:20261223-weapon-stats` для `inventory`, `inventory_grpc` и `inventory_worker`. Сначала обновляйте обработчики инвентаря с поддержкой `ExperiencePerRun`, затем игровой API. Как и для престижа, при следующем обновлении сохраняйте действующую конфигурацию пула воркеров. Новых миграций нет.

Для [тестового пополнения кристаллов](../game_backend/README.md#магазин-валюты) после `weapons.yaml` подключите `-f /opt/vatican-defendor/updates/20261223-crystals-250/crystals.yaml`. Он задаёт образ `vatican-game:20261223-android21-crystals-250` для `game_backend` и `game_rewards`. На Sacura опубликована версия 2 магазина с набором 250 кристаллов. Цена 10 $ показывается только в интерфейсе. При дальнейшем обновлении сохраните список `VD_TEST_GEM_ACCOUNTS`, поддержку роли `ADMIN` и действующую конфигурацию пула воркеров.

### Обновление 18 декабря 2026 года

На Sacura развёрнут Linux Dedicated Server Unity 6000.6.6f1 с протоколом 18 и выпуском `sha256-c67f77fb1d2ae32ceff8c7811cf039130a70c4628e149623dfa58684b6f5596c`. Источник сборки — текущее рабочее состояние `feature/map-swipe` с незакоммиченными изменениями. Сетевой код, игровые модули, bootstrap, сетевые prefab, выбранный ContentRelease, Packages и ProjectSettings совпадали с `feature/tap-construction`. Сохранённая вершина `feature/map-swipe` использует протокол 17 и с этим сервером несовместима.

Контент опубликован через внутренний API; прежние правила прогрессии и наград скопированы для нового выпуска без изменения баланса. Игровые API и workers обновлены образом `vatican-game:20261218-protocol18`, применена миграция `0004_infernal_circles`. HTTPS readiness и загрузка нового контента вернули 200. Образ dedicated server — `vatican-dedicated-server:20261218-protocol18`, также назначенный тегу `production`.

Backend обновлён локальным образом без Git push. При ручном обслуживании до следующего согласованного Git-развёртывания обязательно добавлять `/opt/vatican-defendor/updates/20261218-protocol18/backend-image.yaml` после основных Compose-файлов: активный Git-релиз сам по себе ещё содержит прежние исходники backend.

```sh
cd /opt/vatican-defendor/current/backend/infra
docker compose --env-file /etc/vatican-defendor/backend.env -p vatican-prod \
  -f compose.yaml -f compose.sacura.yaml \
  -f /opt/vatican-defendor/updates/20261218-protocol18/backend-image.yaml \
  up -d --no-build --no-deps game_backend game_rewards game_rating_results
```

Резервные копии обоих env-файлов, прежний Linux output, исходные файлы упаковки и дамп игровой БД находятся в `/opt/vatican-defendor/updates/20261218-protocol18`; прежние образы сохранены тегами `before-20261218`. Старый backend ожидает схему 0003, поэтому один лишь возврат его образа после миграции не является проверенным откатом. Данные и тома при обновлении не удалялись.

Реальный клиент текущего проекта в Unity Editor подключился через публичный HTTPS backend и DTLS, получил `InGame`, 189 ghost-сущностей и 5 противников. Перемещение героя на 13,7 м подтвердили клиентское состояние и серверный журнал. NetCode один раз сообщил `Large serverTick prediction error` с коррекцией примерно на 10 тиков; соединение сохранилось. Проверка не подтверждает плавность игры без замечаний. Физическое Android-устройство не было подключено, APK отдельно не запускался. Тестовый забег закрыт через серверный abandon без наград, Play Mode остановлен, временные настройки Editor восстановлены. Последующий другой забег не изменялся.

Локальные артефакты сборки и итоговая серверная сверка сохранены в `M:/Prototypes/VaticanDefendor-Sacura-20261218`. Для работы прочитаны Unity skills `build-multiplayer-game`, `unity-cli`, `unity-pipeline`, а также локальные страницы `network-connection.md`, `scripts.md`, `editor-lifecycle-and-observability.md`, `build-and-compilation.md` и `runtime.md` соответствующих установленных пакетов.

### Android APK и отмена публикации

18 декабря по указанию пользователя с Sacura удалены ранее опубликованные `VaticanDefendor-map-swipe.apk`, `VaticanDefendor-tap-construction.apk` и `manifest.json`. Маршрут `/vatican-builds/*` удалён из активного внешнего Caddyfile и из `Caddyfile.sacura`. Caddy проверен и перезагружен без перезапуска игрового сервера. Readiness backend остался успешным. Новый единый APK хранится локально в `Builds/UnifiedClient`; размещать клиентские установщики на игровом сервере без отдельного поручения не требуется.

Единый APK использует backend Sacura и идентификатор `com.local.activecombat`. Переключатель «Управление» доступен в настройках главного меню и паузы; выбор сохраняется локально. Подпись — прежний Android debug-сертификат, поэтому APK устанавливается поверх прежних вариантов без удаления данных. Это Development-сборка для проверки.

Если повторная сборка в открытом Editor сообщает `Parent directory must exist` для `Assets/netcode-build-assets-temp/script-order.asset`, перед сборкой создать физический временный каталог и выполнить синхронный `AssetDatabase.Refresh`. У NetCode 6.6 обработчик завершения удаляет каталог через файловый API, поэтому запись AssetDatabase может временно отставать от файловой системы. Итоговый BuildReport должен содержать `Succeeded` и ноль ошибок. Каталог генерируется пакетом, не входит в Git и не является игровым ассетом.
