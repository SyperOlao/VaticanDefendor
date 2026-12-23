"""Forward durable join receipts on the Sacura host. Idempotent by run ID."""
import fcntl
import json
from pathlib import Path
import subprocess
from uuid import UUID


def clickhouse(query, rows=()):
    payload = ''.join(json.dumps(row) + '\n' for row in rows)
    return subprocess.run(['docker', 'exec', '-i', 'vatican-prod-clickhouse-1', 'sh', '-c',
        'exec clickhouse-client --user "$CLICKHOUSE_USER" --password "$CLICKHOUSE_PASSWORD" --query "$1"',
        'client', query], text=True, input=payload, stdout=subprocess.PIPE, timeout=30, check=True).stdout


def collect(root):
    roster = json.loads((root / 'roster.json').read_text())
    participants = {p['accountId']: p for p in roster['participants']}
    receipts = []
    files = []
    for path in sorted((root / 'events').glob('*.json'))[:500]:
        row = json.loads(path.read_text())
        if (row['accountId'] not in participants or str(UUID(row['runId'])) != path.stem
                or type(row['wood']) is not int or type(row['joinedMs']) is not int
                or not isinstance(row['weapon'], str)):
            raise ValueError(f'Invalid join receipt: {path.name}')
        receipts.append(dict(player_id=row['accountId'], run_id=row['runId'], joined_ms=row['joinedMs'],
                             actual_wood=row['wood'], actual_weapon=row['weapon']))
        files.append(path)
    if files:
        clickhouse('INSERT INTO vatican_bi.starter_joins FORMAT JSONEachRow', receipts)
        for path in files:
            path.replace(root / 'archive' / path.name)


if __name__ == '__main__':
    root = Path(__file__).resolve().parent
    with (root / 'collect.lock').open('w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        collect(root)
