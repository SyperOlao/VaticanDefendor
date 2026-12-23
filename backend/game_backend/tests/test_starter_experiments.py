import json
from uuid import UUID, uuid4

import pytest

from vatican_backend.application.ports import Principal
from vatican_backend.persistence.postgres.tables import Profile, Run
from .support import FakeAuth, assigned_run, player_for, result_body, server_header

PATH = '/v1/shop-console/experiments'
PLAYERS = '/v1/shop-console/experiment-players'
ADMIN = {'Authorization': 'Bearer editor'}


@pytest.fixture
def console(backend, monkeypatch):
    client, _, slot = backend
    auth = FakeAuth.authenticate
    monkeypatch.setattr(FakeAuth, 'authenticate', lambda self, token:
        Principal(self.account_id, False, ('ADMIN',)) if token == 'editor' else auth(self, token))
    other = uuid4()
    with client.app.state.database.transaction() as session:
        session.add(Profile(account_id=other, version=1, display_name='Another'))
    settings = dict(id=None, name='Weapons', status='active', version=0,
                    groups=[dict(name='A', wood=150, stone=0, iron=0, weapon='sword.common'),
                            dict(name='B', wood=421, stone=63, iron=7, weapon='axe.epic')],
                    members={player_for(client)['accountId']: 1, str(other): 0})
    return client, slot, settings


def test_access_validation_and_conflicts(console):
    client, _, body = console
    player = {'Authorization': 'Bearer test-token'}
    for path in (PATH, PLAYERS):
        assert client.get(path).status_code == 401
        assert client.get(path, headers=player).status_code == 403
    assert client.put(PATH, headers=player, json=body).status_code == 403
    assert {p['id'] for p in client.get(PLAYERS, headers=ADMIN).json()} == set(body['members'])
    for patch in [{'wood': -1}, {'iron': 1000001}, {'stone': True}, {'weapon': 'unknown'}, {'name': 'B'}]:
        invalid = [{**body['groups'][0], **patch}, body['groups'][1]]
        assert client.put(PATH, headers=ADMIN, json={**body, 'groups': invalid}).status_code == 422
    for members in [{}, {'bad': 0}, {str(uuid4()): 1}, {player_for(client)['accountId']: 2}]:
        assert client.put(PATH, headers=ADMIN, json={**body, 'members': members}).status_code == 422
    assert not client.get(PATH, headers=ADMIN).json()['tests']
    saved = client.put(PATH, headers=ADMIN, json=body).json()['tests'][0]
    assert client.put(PATH, headers=ADMIN, json=body).status_code == 409
    saved.pop('results')
    assert client.put(PATH, headers=ADMIN, json={**saved, 'status': 'paused'}).status_code == 200
    assert client.put(PATH, headers=ADMIN, json=saved).status_code == 409
    assert client.put(PATH, headers=ADMIN, json=body).status_code == 200


def test_run_uses_pinned_kit_without_overwriting_inventory(console):
    client, slot, body = console
    saved = client.put(PATH, headers=ADMIN, json=body).json()['tests'][0]
    saved.pop('results')
    pending = assigned_run(client, slot, player_for(client))
    kit = json.loads(pending['weaponsJson'])
    assert kit['StarterTestId'] == saved['id'] and kit['StarterGroup'] == 'B'
    assert (kit['StarterWood'], kit['StarterStone'], kit['StarterIron']) == (421, 63, 7)
    assert kit['Weapons'][0]['ConfigurationId'] == 'axe.epic'
    assert kit['Loadout'] == [kit['Weapons'][0]['InstanceId']]
    assert client.put(PATH, headers=ADMIN, json={**saved, 'status': 'paused'}).status_code == 200
    with client.app.state.database.transaction() as session:
        run = session.get(Run, UUID(pending['runId']))
        assert run.weapon_snapshot['Weapons'][0]['ConfigurationId'] == 'sword.common'
        assert run.starter_snapshot['wood'] == 421
    response = client.post(f"/internal/servers/{slot.server_id}/results", headers=server_header(slot),
                           json=result_body(pending, 'defeat'))
    assert response.status_code == 200
    report = client.get(PATH, headers=ADMIN).json()['tests'][0]['results'][0]
    assert (report['starts'], report['completed'], report['wins'], report['version']) == (1, 1, 0, 1)
    assert report['kit']['weapon'] == 'axe.epic'
    new = assigned_run(client, slot, player_for(client))
    assert 'StarterTestId' not in json.loads(new['weaponsJson'])
