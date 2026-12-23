"""Exercise real ClickHouse joins and statistical metrics in a disposable BI database."""
import math
import os
from pathlib import Path
from uuid import uuid4

from serving import identifier
from starter import FACTORS
from verify import client


def verify(admin):
    src = identifier(os.environ.get('VD_SUPERSET_BI_DATABASE', 'vatican_bi'))
    scratch = identifier('starter_check_' + uuid4().hex)
    admin.command('CREATE DATABASE ' + scratch)
    try:
        admin.command(f'CREATE TABLE {scratch}.runs_snapshot AS {src}.runs_snapshot')
        sql = Path(__file__).with_name('sql').joinpath('06_starter.sql').read_text()
        for statement in sql.format(bi=scratch).split(';'):
            if statement.strip():
                admin.command(statement.strip())
        players = [str(uuid4()) for _ in range(6)]
        roster = [[player, f'probe-{i}', arm, 300 if arm[0] == 'B' else 150,
                   'spear.common' if arm[1] == 'B' else 'sword.common', int(i == 4)]
                  for i, (player, arm) in enumerate(zip(players, ['AA', 'AB', 'BA', 'BB', 'BB']))]
        admin.insert(scratch + '.starter_roster', roster,
                     column_names=['player_id','test_login','arm','wood','weapon','pilot'])
        effect = 'SELECT factor,' + ','.join(v[0] for v in FACTORS.metrics.values()) + f' FROM {scratch}.starter_factors GROUP BY factor'
        assert all(r[5] is None for r in admin.query(effect).result_rows)
        runs = [str(uuid4()) for _ in range(7)]
        joins = [[p, runs[i], 1000, row[3], row[4]] for i, (p, row) in enumerate(zip(players, roster))]
        joins[2][3] = 150
        joins.extend([joins[0], [players[0], runs[6], 2000, 150, 'sword.common']])
        admin.insert(scratch + '.starter_joins', joins)
        # Player 0's later win and player 5's result cannot replace the missing first result.
        admin.insert(scratch + '.runs_snapshot',
            [[runs[i], players[i % 6], 'victory' if i >= 2 else 'defeat'] for i in range(1,7)],
            column_names=['run_id', 'player_id', 'outcome'])
        totals = f'SELECT count(),sum(starts),sum(mismatch),sum(finished),sum(won) FROM {scratch}.starter_results'
        assert admin.query(totals).first_row == (5,6,1,4,3)
        admin.insert(scratch + '.runs_snapshot', [[runs[0],players[0],'defeat', 41750]],
                     column_names=['run_id', 'player_id', 'outcome','occurred_at'])
        assert admin.query(f'SELECT count(elapsed_sec), max(elapsed_sec) FROM {scratch}.starter_results').first_row == (1,40.75)
        values = {row[0]:row[1:] for row in admin.query(effect).result_rows}
        wood, weapon = values['Дерево 150 → 300'], values['Меч → копьё']
        assert wood[:5] == (2,0,2,1,100) and weapon[:5] == (2,0.5,2,0.5,0)
        assert math.isclose(wood[5],100*(1-math.sqrt(2)*3.8416/5.8416),abs_tol=1e-6)
        assert math.isclose(wood[6],100) and weapon[5] < 0 < weapon[6]
        # Historical probes must not claim a grant that shared initialization overwrote.
        admin.command(f"INSERT INTO {scratch}.starter_joins SELECT '{players[5]}','{runs[5]}',"
                      "toUnixTimestamp('2026-12-23 15:36:00','UTC') * 1000,150,'sword.common'")
        admin.insert(scratch + '.starter_roster', [[players[5], 'reset', 'AA', 150, 'sword.common', 1]],
                     column_names=['player_id','test_login','arm','wood','weapon','pilot'])
        audit = f"SELECT mismatch, received FROM {scratch}.starter_results WHERE test_login='reset'"
        assert admin.query(audit).first_row == (1, 'Сброс карты / sword.common')
        print('Starter joins, missing outcomes, retries, isolation and intervals passed')
    finally:
        admin.command('DROP DATABASE ' + scratch)


if __name__ == '__main__':
    admin = client()
    try:
        verify(admin)
    finally:
        admin.close()
