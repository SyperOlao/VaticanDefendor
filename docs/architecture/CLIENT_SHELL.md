# Клиентский Shell

## Граница интерфейса и ECS

При загрузке боевого экрана `ClientShellComposition` связывает адаптер сессии и систему отображения с одним клиентским миром. `ClientShellView` получает их через `IClientSessionPort` и `IClientWorldPresentation`. Экран и виджеты не ищут мир, не создают ECS-системы и не читают компоненты или буферы.

`NetcodeClientSessionPort` преобразует состояние матча, героя, снаряжения и построек в клиентские снимки. Он определяет ближайшую доступную постройку и стоимость действий по общим правилам строительства. Сервер по-прежнему проверяет команды. `ClientShellPresenter` передаёт модель экрана в `Render`. Массивы снимков используются повторно и действительны до следующего обновления данных адаптером.

В `LateUpdate` экран получает поверхность карты и данные чисел урона через `IClientWorldPresentation`. Запросы принадлежат системе отображения клиентского мира. Она заполняет переиспользуемый список значениями для текущего кадра. Экран проецирует позиции в боевую камеру, отбрасывает невидимые элементы и заполняет до 32 надписей. Через тот же контракт экран задаёт камеры и цель для обработки перекрытий и получает высоту моделей для подписей.

## Историческое описание UI-стенда этапа 3

Клиентская Development Build содержит `NetworkPrototype.unity` и сохранённую `ActiveCombat.unity`. Bootstrap создаёт один `GameClient` World и загружает вторую сцену добавочно. `ClientShellView` на `MobileCombatCanvas` связывает сохранённые `MainMenu`, `SettingsModal`, `PauseOverlay`, `TacticalMapCanvas` и `BattleRenderSurface` с `ClientShellPresenter`. В server build включена только `NetworkPrototype.unity`; код Shell исключён из dedicated player.

`IClientSessionPort` — граница UI и сетевого мира. `NetcodeClientSessionPort` читает фазу подключения и позицию локального ghost, принимает запрос подключения и передаёт клиентское намерение `ClientMoveIntent`. Только `ClientMoveInputSystem` переносит его в Netcode input. Сервер по-прежнему проверяет ввод и рассчитывает движение. `RunId` и `ContentReleaseId` на экране взяты из параметров запуска клиента; сервер отдельно проверяет их и право доступа. Эти строки показаны для диагностики и ничего не доказывают.

Кнопка Start запускает транспортное соединение; Connecting блокирует повторный Start; Lost и Error показывают причину и Retry. В Game работают WASD/стрелки, Shift и touch drag в нижней области. Menu открывает локальное меню без остановки сервера; Leave закрывает соединение и возвращает в Launch. Настройки позволяют поменять локальную высоту верхней карты между 1/4 и 1/3. Параметры жеста берутся из сохранённого `CombatBalance.asset`; боевые значения не читаются UI. Каждое касание закрепляется за одним регионом (интерфейс, карта, бой, разделитель) до завершения или закрытия экрана. Пока сервер не публикует бой, ресурсы и строительство, соответствующие старые элементы скрыты.

Обе камеры используют одну сцену и один реплицированный ghost: сохранённый `Knight.prefab` следует локальному герою в нижней области, маркер на слое карты следует той же позиции сверху. `CombatRenderSurface` продолжает владеть RenderTexture и освобождает его при уничтожении сцены. Shell удаляет свои подписки и временные визуальные экземпляры при выключении.

Подготовить сохранённую сцену и отдельный UI-стенд:

```powershell
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.6.6f1\Editor\Unity.exe'
& $unity -batchmode -nographics -quit -projectPath 'F:\projects\VaticanDefendor' -executeMethod VaticanDefendor.Editor.ClientShellAssets.Prepare -logFile 'F:\projects\VaticanDefendor\Builds\Stage3-prepare.log'
```

Стенд `Assets/ActiveCombat/Network/ClientUiStand.unity` открывается в Editor Play Mode. Он использует те же `ClientShellView`, `ClientShellPresenter`, `ClientShellViewModel` и `IClientSessionPort`, но явно показывает *simulated session* и кнопки Connected/Lost/Rejected/Idle. Он подходит для независимой работы над экранными состояниями и не является сетевой проверкой. Для настоящего запуска используйте команды из `../../backend/docs/unity_dedicated_server/NETWORK_RUN.md` с графическим клиентом без `-batchmode`; клиентская сборка теперь показывает сохранённую сцену и Shell вместо капсулы прототипа.
