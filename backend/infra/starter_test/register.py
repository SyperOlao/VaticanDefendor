"""Create balanced blocks of four new, unprivileged Sacura accounts. Keep secrets local."""
import argparse
import json
import os
from pathlib import Path
import secrets
import requests

RELEASE = 'sha256-c67f77fb1d2ae32ceff8c7811cf039130a70c4628e149623dfa58684b6f5596c'
BASE = 'https://sacura-test.duckdns.org/v1/'


session = requests.Session()


def api(endpoint, credentials=None, token=None):
    headers = {'Content-Type': 'application/json'}
    if token:
        headers['Authorization'] = 'Bearer ' + token
    response = session.request('POST' if credentials else 'GET', BASE + endpoint,
                               json=credentials, headers=headers, timeout=30)
    response.raise_for_status()
    return response.json()


def block(prefix, pilot):
    arms = [('AA', 150, 'sword'), ('BA', 300, 'sword'), ('AB', 150, 'spear'), ('BB', 300, 'spear')]
    secrets.SystemRandom().shuffle(arms)
    return [dict(login=f'{prefix}{i}', password=secrets.token_urlsafe(15) + 'A7!', arm=arm,
                 wood=wood, weapon=kind + '.common', pilot=pilot)
            for i, (arm, wood, kind) in enumerate(arms, 1)]


def save(path, data):
    tmp = path.with_suffix('.tmp')
    tmp.write_text(json.dumps(data, indent=2) + '\n')
    tmp.replace(path)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('directory', type=Path)
    parser.add_argument('--verify', action='store_true')
    parser.add_argument('--blocks', type=int, default=2)
    args = parser.parse_args()
    os.umask(0o077)
    args.directory.mkdir(exist_ok=True)
    path = args.directory / 'accounts.json'
    if not path.exists():
        if args.verify or args.blocks < 1:
            parser.error('A new cohort needs at least one manual block')
        prefix = 'vdtest' + secrets.token_hex(3)
        rows = block(prefix + 'auto', True)
        for i in range(args.blocks):
            rows.extend(block(f'{prefix}p{i+1}', False))
        save(path, rows)
    rows = json.loads(path.read_text())
    for row in rows:
        login = {k: row[k] for k in ('login', 'password')}
        if 'accountId' not in row:
            if args.verify:
                raise RuntimeError('Registration incomplete')
            result = api('auth/register', login)
            row.update(accountId=result['accountId'], recoveryCode=result['recoveryCode'])
            save(path, rows)
        if args.verify:
            auth = api('auth/login', login)
            token = auth['accessToken']
            weapons = api('weapons', token=token)
            if (auth['accountId'] != row['accountId'] or api('profile', token=token)['accountId'] != row['accountId']
                    or api('auth/me', token=token)['roles'] or len(weapons['Weapons']) != 1
                    or weapons['Weapons'][0]['ConfigurationId'] != row['weapon']
                    or weapons['Loadout'] != [weapons['Weapons'][0]['InstanceId']]):
                raise RuntimeError('Unexpected test account or loadout: ' + row['login'])
        print(row['login'], row['arm'], row['wood'], row['weapon'], flush=True)
    save(args.directory / 'roster.json', dict(release=RELEASE, participants=[
        {key: row[key] for key in ('login', 'accountId', 'arm', 'wood', 'weapon', 'pilot')} for row in rows]))


if __name__ == '__main__':
    main()
