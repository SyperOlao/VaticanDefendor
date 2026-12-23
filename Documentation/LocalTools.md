# Локальные инструменты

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
