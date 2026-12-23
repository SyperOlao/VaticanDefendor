# Правила Assets

Все документы этой папки — действующие инструкции области Assets, перенесённые из Assets/AGENTS.md без потери исходного текста. Перед изменением системы полностью читать соответствующий документ; искать пересекающиеся ограничения и в других темах.

- [Код, типы и соглашения](CodeStyle.md)
- [Архитектура и владение данными](Architecture.md)
- [Сборка, проверки и поставка](BuildAndVerification.md)
- [Ассеты, сериализация и миграция](AssetMigration.md)
- [Производительность и измерения](Performance.md)
- [Движение, навигация и приоритеты](MovementAndNavigation.md)
- [Физика и мир](PhysicsAndWorld.md)
- [Рендеринг и оформление](RenderingAndArt.md)
- [Анимация и персонажи](AnimationAndCharacters.md)
- [Интерфейс и ввод](Interface.md)
- [Сценарий обучения](../../architecture/TUTORIAL.md)
- [Сеть, сервер и сессии](NetworkAndSessions.md)
- [Аккаунты и прогресс](AccountsAndProgression.md)
- [Бой и экономика](CombatAndEconomy.md)
- [Контекст, замысел и история](ProjectContext.md)

[Карта обратимого переноса](MigrationManifest.json) фиксирует исходные байты и размещение фрагментов. Для восстановления соединить диапазоны StoredStart/StoredLength в порядке SourceStart, предварительно отменив LinkEdits. Исходник должен совпасть по размеру и SHA-256. После будущих правок смещения могут устареть.
