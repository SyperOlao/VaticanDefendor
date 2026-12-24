# Локальные инструменты

## Репликация боевого импульса

`Tools/CombatReplicationReview.cs` измеряет получение серверного импульса предсказываемым и интерполируемым врагом и выполняет настоящий дэш через ClientMoveIntent. Требует отдельного локального матча `RiverNetworkPlayVerification.Start()` в Play Mode. Инструмент создаёт и удаляет собственную цель, восстанавливает настройку prediction. Матч стенда после проверки нужно завершить. Сетевой транспорт, частоту и границы результатов следует читать из отчёта, два мира одного процесса не заменяют межпроцессный тест.

`StartDelayed` пересоздаёт только миры этого стенда с существующим DevelopmentNetworkSimulator, принудительно выбирает UDP и добавляет 100 ± 15 мс задержки в каждом направлении и 2 % потерь. Общую фабрику драйверов после создания возвращает обратно. `Run` выполняет пять сценариев, включая блок рывка щитом. `SerializerProbe` проверяет интерполяцию позиции и передачу скорости установленным сгенерированным сериализатором. `PreviewRegression` проверяет подавление повторного контакта, неизменность ghost-состояния и возврат после неподтверждённого предпросмотра.

## Игровые процессы на Sacura

`backend/unity_dedicated_server/ScaleWorkers.py` управляет числом запущенных игровых процессов на сервере. Через SSH на Sacura выполните `python3 /opt/vatican-defendor/ScaleWorkers.py` для четырёх процессов по умолчанию. Числовой аргумент задаёт общее количество, включая основной. Аргумент `--status` только показывает состояние. При уменьшении занятые процессы защищены. Секреты и отдельные тома остаются на сервере для повторного запуска.

## Согласованный выпуск Android и сервера Sacura

`Tools/ReleaseSacuraAndroid.py` готовит backend из текущих исходников и использует уже собранный Linux-образ указанного протокола. Подключение использует проверку закреплённого SSH-ключа из существующего `KingBattle-Unity/Tools/Deployment/DeployServer.py`. Пароль передаётся одной строкой через stdin и не сохраняется инструментом.

`stage` проверяет серверный manifest, сохраняет состояние контейнеров, Caddy и дамп игровой БД в закрытом каталоге выпуска. `activate` переключает только свободный слот, обновляет три игровых backend-процесса и выделенный сервер, отключает браузерные маршруты и сохраняет тома. При ошибке переключения возвращает прежние Compose-конфигурации и Caddy. Код завершения 4 с `Status=busy` означает, что активный матч оставлен работающим. `check` читает протокол и состояние пула и проверяет публичную готовность API. Перед `activate` требуется поручение пользователя на обновление сервера и отключение браузерной версии.

```powershell
python Tools/ReleaseSacuraAndroid.py stage --release 20261223-android21
python Tools/ReleaseSacuraAndroid.py activate --release 20261223-android21
python Tools/ReleaseSacuraAndroid.py check --release 20261223-android21
```

## Проверка переработанного обучения

`Tools/TutorialReworkVerification.cs` проверяет текущий учебный матч в Play Mode. После запуска обучения методы `Tower`, `Overview`, `ChurchOrder`, `Forge`, `Wave`, `Hub` выполняются по порядку. Проверка переводит учебный сценарий в седьмую главу, отправляет строительные команды через клиентский порт, ждёт настоящих атак башни и завершения улучшений. На финальной волне она наносит врагам серверный урон для проверки перехода, затем выполняет удары копьём и топором через игровой ввод. Между `ChurchOrder` и `Forge` нужно дождаться окончания улучшения церкви. Инструмент меняет только локальный учебный матч.

`Death` отдельно проверяет сценарную смерть от копейщика и возрождение. `StartOverview` проверяет обзор производственных зданий на новой сессии, включая доступный источник в радиусе каждого производства. `StartFinalWave` проверяет инициализацию точек появления, финальную волну и переход к хабу на новой сессии. `Observe` возвращает состояние учебного матча для диагностики, `FinishHub` позволяет отдельно проверить завершающую практику топора и выход в хаб.

```powershell
unity command run_script --file Tools/TutorialReworkVerification.cs --entry TutorialReworkVerification.Tower --timeout 60 --timeout_ms 55000 --project-path M:/Prototypes/VaticanDefendor --caller plugin --skill unity-pipeline --format json
```

## Физический скелет игрока

`Tools/BuildPlayerRagdoll.cs` создаёт `Assets/Resources/EnemyRagdolls/Player.prefab` штатным Unity Ragdoll Wizard из модели и нормализованных пропорций `Player.asset`. Номера тел соответствуют индексам костей ECS. Инструмент выполняется вне Play Mode.

```powershell
unity command run_script --file Tools/BuildPlayerRagdoll.cs --entry BuildPlayerRagdoll.Main --project-path M:/Prototypes/VaticanDefendor --caller plugin --skill unity-pipeline --format json
```

Проверка текущей реализации выполнялась временным `Temp/HeroRagdollReview.cs` через `run_script`. Сценарий наносит серверный смертельный удар, сверяет физические тела с костями ECS и направление отбрасывания, затем проверяет восстановление анимации после возрождения. Файл находится вне Assets и не включается в игру.

## Настенные факелы

`Tools/WallTorchVerification.cs` проверяет частоту факелов в локальном матче, созданном `RiverNetworkPlayVerification.Start()` в Play Mode. `WallTorchVerification.Run` добавляет девять тестовых секций, проверяет три факела при интервале 3, переключение 3 → 1 → 3, улучшение секции и удаление её факела без перестановки соседних. В конце восстанавливает настройку и удаляет собственные тестовые секции.

```powershell
unity command run_script --file Tools/WallTorchVerification.cs --entry WallTorchVerification.Run --timeout 60 --timeout_ms 55000 --project-path M:/Prototypes/VaticanDefendor --caller plugin --skill unity-pipeline --format json
```

Для создания префаба `WallTorch` и его меша использовался временный сценарий `Temp/WallTorch.cs` через Unity Pipeline `run_script`. Сценарий `Temp/WallLightingReview.cs` сравнивал пять пролётов трёх уровней с факелами и без них в копии сцены ActiveCombat. Оба сценария находятся в рабочем каталоге Unity и не нужны для сборки игры.

## Оптимистические операции аккаунта

`Tools/OptimisticAccountServer.py` запускает изолированный HTTP API на loopback-порту 9278. Перед прогоном запускайте новый процесс сервера, чтобы получить отдельный аккаунт и исходное состояние. Сервер имитирует задержку, потерю ответа и бизнес-отказы. Настоящие backend и аккаунты не используются.

`Tools/OptimisticAccountVerification.cs` проверяет клиентскую очередь, локальное применение, откаты, восстановление после перезапуска и сохранение выбранного оружия после серверной выдачи. Проверка создаёт собственный временный интерфейс и закрывает его по завершении.

```powershell
python Tools/OptimisticAccountServer.py
```

В другом процессе выполняется проверка. Перед прогоном включите Play Mode через Unity CLI.

```powershell
unity command editor_play --project-path M:/Prototypes/VaticanDefendor --caller plugin --skill unity-pipeline --format json
unity command run_script --file Tools/OptimisticAccountVerification.cs --entry OptimisticAccountVerification.Main --timeout 60 --timeout_ms 55000 --project-path M:/Prototypes/VaticanDefendor --caller plugin --skill unity-pipeline --format json
```
