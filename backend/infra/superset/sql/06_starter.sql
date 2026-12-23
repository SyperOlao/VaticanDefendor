CREATE TABLE IF NOT EXISTS {bi}.starter_roster
(
    player_id UUID, test_login String, arm String, wood UInt16, weapon String,
    pilot UInt8, enrolled_at DateTime64(3, 'UTC') DEFAULT now64(3)
)
ENGINE = MergeTree ORDER BY player_id;

CREATE TABLE IF NOT EXISTS {bi}.starter_joins
(
    player_id UUID, run_id UUID, joined_ms UInt64, actual_wood UInt16, actual_weapon String
)
ENGINE = ReplacingMergeTree ORDER BY (player_id, run_id);

CREATE OR REPLACE VIEW {bi}.starter_results SQL SECURITY DEFINER AS
SELECT p.player_id AS player_id, p.test_login AS test_login, p.enrolled_at AS enrolled_at,
    p.pilot AS pilot, p.arm AS arm, p.wood AS wood, p.weapon AS weapon,
    concat(p.arm, '   /   ', toString(p.wood), '   /   ', if(p.weapon='sword.common','Меч','Копьё')) AS kit,
    ifNull(j.attempts, 0) AS starts,
    toUInt8(starts > 0) AS exposed,
    -- Four Unity probes logged the selected kit before the map reset their balances.
    -- Preserve the raw events and flag the unverified grants in the pilot report.
    toUInt8(p.pilot = 1 AND j.first_ms >= toUnixTimestamp('2026-12-23 15:35:00', 'UTC') * 1000
        AND j.first_ms < toUnixTimestamp('2026-12-23 15:38:00', 'UTC') * 1000) AS reset_by_map,
    toUInt8(exposed AND (reset_by_map OR j.actual_wood != p.wood OR j.actual_weapon != p.weapon)) AS mismatch,
    toUInt8(CAST(ifNull(r.outcome, '') AS String) != '') AS finished,
    toUInt8(CAST(ifNull(r.outcome, '') AS String) = 'victory') AS won,
    multiIf(reset_by_map, concat('Сброс карты / ', j.actual_weapon),
        exposed, concat(toString(j.actual_wood), ' / ', j.actual_weapon), '—') AS received,
    multiIf(won, 'Победа', finished, 'Поражение', exposed, 'Нет итога', 'Ждёт входа') AS result,
    if(finished AND toUnixTimestamp64Milli(r.occurred_at) >= toInt64(j.first_ms),
        (toUnixTimestamp64Milli(r.occurred_at) - toInt64(j.first_ms)) / 1000., NULL) AS elapsed_sec,
    if(finished, r.hero_kills, NULL) AS kills,
    if(finished, r.building_upgrades, NULL) AS upgrades,
    if(finished, r.church_level, NULL) AS church,
    if(finished, r.xp_granted, NULL) AS xp
FROM {bi}.starter_roster AS p
LEFT JOIN (
    SELECT player_id, count() AS attempts, min(joined_ms) AS first_ms,
        argMin(run_id, (joined_ms, run_id)) AS first_run,
        argMin(actual_wood, (joined_ms, run_id)) AS actual_wood,
        argMin(actual_weapon, (joined_ms, run_id)) AS actual_weapon
    FROM {bi}.starter_joins FINAL GROUP BY player_id
) AS j ON j.player_id = p.player_id
LEFT JOIN {bi}.runs_snapshot AS r ON r.player_id = p.player_id AND r.run_id = j.first_run;

CREATE OR REPLACE VIEW {bi}.starter_factors SQL SECURITY DEFINER AS
SELECT *, factor, if(factor = 'Дерево 150 → 300', wood = 300, weapon = 'spear.common') AS treatment
FROM {bi}.starter_results
ARRAY JOIN ['Дерево 150 → 300','Меч → копьё'] AS factor
WHERE pilot = 0;
