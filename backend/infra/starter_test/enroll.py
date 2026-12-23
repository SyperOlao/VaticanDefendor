"""Install a verified roster on Sacura. Reject reassignment or duplicate identities."""
import json
from pathlib import Path
from uuid import UUID

from collect import clickhouse


def assignments(config):
    if config['release'] != 'sha256-c67f77fb1d2ae32ceff8c7811cf039130a70c4628e149623dfa58684b6f5596c':
        raise ValueError('This test requires the 150 wood baseline release')
    result = {}
    seen = set()
    for row in config['participants']:
        player = str(UUID(row['accountId']))
        arm = row['arm']
        if (arm not in ('AA', 'AB', 'BA', 'BB') or type(row['pilot']) is not bool
                or row['wood'] != (150 if arm[0] == 'A' else 300)
                or row['weapon'] != ('sword.common' if arm[1] == 'A' else 'spear.common')
                or player in result or row['login'] in seen):
            raise ValueError('Inconsistent starter assignment')
        seen.add(row['login'])
        result[player] = dict(player_id=player, test_login=row['login'], arm=arm, wood=row['wood'],
                              weapon=row['weapon'], pilot=int(row['pilot']))
    return result


if __name__ == '__main__':
    roster = assignments(json.loads(Path('roster.json').read_text()))
    old = clickhouse('SELECT player_id,test_login,arm,wood,weapon,pilot '
                     'FROM vatican_bi.starter_roster FORMAT JSONEachRow')
    for line in old.splitlines():
        previous = json.loads(line)
        if roster.pop(previous['player_id'], None) != previous:
            raise ValueError('Cannot change a previous assignment')
    if roster:
        clickhouse('INSERT INTO vatican_bi.starter_roster (player_id,test_login,arm,wood,weapon,pilot) '
                   'FORMAT JSONEachRow', roster.values())
    print('New assignments:', len(roster))
