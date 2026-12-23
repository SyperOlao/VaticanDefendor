# Локальные инструменты

## Физический скелет игрока

`Tools/BuildPlayerRagdoll.cs` создаёт `Assets/Resources/EnemyRagdolls/Player.prefab` штатным Unity Ragdoll Wizard из модели и нормализованных пропорций `Player.asset`. Номера тел соответствуют индексам костей ECS. Инструмент выполняется вне Play Mode.

```powershell
unity command run_script --file Tools/BuildPlayerRagdoll.cs --entry BuildPlayerRagdoll.Main --project-path M:/Prototypes/VaticanDefendor --caller plugin --skill unity-pipeline --format json
```

Проверка текущей реализации выполнялась временным `Temp/HeroRagdollReview.cs` через `run_script`. Сценарий наносит серверный смертельный удар, сверяет физические тела с костями ECS и направление отбрасывания, затем проверяет восстановление анимации после возрождения. Файл находится вне Assets и не включается в игру.
