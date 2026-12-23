from concurrent.futures import ThreadPoolExecutor
from copy import deepcopy
from dataclasses import replace
from uuid import UUID, uuid4

from vatican_backend.application.ports import Principal
from vatican_backend.application.prestige import victory_rate
from vatican_backend.domain.models import RewardPolicy
from .support import FakeAuth
from vatican_backend.application.commands import ServerRegistration
from vatican_backend.persistence.postgres.tables import Run
from .test_local_runs import local_game, start
from .test_prestige import AUTH, CODE, prestige_game, buy, drain

PATH = '/v1/shop-console/prestige'
ADMIN = {'Authorization': 'Bearer editor'}


def editor(world, monkeypatch):
    auth = FakeAuth.authenticate
    monkeypatch.setattr(FakeAuth, 'authenticate', lambda self, token:
        Principal(self.account_id, False, ('ADMIN',)) if token == 'editor' else auth(self, token))
    service = world['service']
    service.settings = replace(service.settings, reward_policies={'release': RewardPolicy(3)})
    return world['client']


def test_prestige_console(prestige_game, monkeypatch):
    w = prestige_game
    client = editor(w, monkeypatch)
    assert client.get(PATH).status_code == 401
    assert client.get(PATH, headers=AUTH).status_code == 403
    original = client.get(PATH, headers=ADMIN).json()
    assert original['rates']['dedicated'] == {'release': 3}
    assert client.put(PATH, headers=AUTH, json=original).status_code == 403
    data = deepcopy(original)
    data['rates']['dedicated']['release'] = 0
    assert client.put(PATH, headers=ADMIN, json=data).status_code == 422
    data['rates']['dedicated']['release'] = 25
    data['disabled'] = ['wall.health']
    levels = next(u for u in data['upgrades'] if u['code'] == CODE)['levels']
    levels.pop()
    levels[0].update(cost=39, modifierValue='0.12')
    assert client.put(PATH, headers=ADMIN, json=data).status_code == 422
    levels[0]['modifierValue'] = '0.075000'
    with ThreadPoolExecutor(max_workers=2) as pool:
        results = list(pool.map(lambda _: client.put(PATH, headers=ADMIN, json=data), range(2)))
    assert sorted(r.status_code for r in results) == [200, 409]
    saved = next(r.json() for r in results if r.status_code == 200)
    assert client.get(PATH, headers=ADMIN).json() == saved
    assert saved['version'] == 1
    with w['service'].uow() as work:
        assert victory_rate(work, w['service'].settings, 'dedicated', 'release', 3) == 25
        assert victory_rate(work, w['service'].settings, 'dedicated', 'other', 3) == 3
    visible = client.get('/v1/prestige-upgrades', headers=AUTH).json()
    assert visible['rulesetId'] == saved['rulesetId']
    assert len(visible['upgrades']) == 7
    assert next(u for u in visible['upgrades'] if u['code'] == CODE)['levels'] == levels
    def purchase(code, version):
        return client.post('/v1/prestige-upgrades/purchases', headers=AUTH, json={
            'code': code, 'rulesetId': version, 'expectedLevel': 0, 'requestKey': str(uuid4())})
    assert purchase(CODE, original['rulesetId']).status_code == 409
    assert purchase('wall.health', saved['rulesetId']).status_code == 409
    assert purchase(CODE, saved['rulesetId']).json()['cost'] == 39
    saved['disabled'] = []
    assert client.put(PATH, headers=ADMIN, json=saved).json()['version'] == 2
    assert len(client.get('/v1/prestige-upgrades', headers=AUTH).json()['upgrades']) == 8


def test_new_levels_keep_paid_and_pending_bonuses(prestige_game, monkeypatch):
    w = prestige_game
    client = editor(w, monkeypatch)
    key = uuid4()
    buy(w, key)
    data = client.get(PATH, headers=ADMIN).json()
    levels = next(u for u in data['upgrades'] if u['code'] == CODE)['levels']
    levels[0].update(cost=17, modifierValue='0.01')
    levels[1]['modifierValue'] = '0.04'
    assert client.put(PATH, headers=ADMIN, json=data).status_code == 422
    drain(w)
    assert client.put(PATH, headers=ADMIN, json=data).status_code == 422
    levels[1]['modifierValue'] = '0.06'
    assert client.put(PATH, headers=ADMIN, json=data).status_code == 200
    assert buy(w, key)['cost'] == 100
    assert w['service'].catalog(w['account'])['bonuses']['upgrades'][0]['modifierValue'] == '0.050000'


def test_published_rates_only_affect_new_runs(prestige_game, local_game):
    w = prestige_game
    service = w['service']
    runs = w['client'].app.state.use_cases.runs
    local_game[1].settings = runs.settings = service.settings
    data = service.editor()
    local_id = local_game[4]['policyId']
    release = 'sha256-test-release'
    data['rates']['local'][local_id] = 12
    data['rates']['dedicated'][release] = 17
    data = service.update(data)
    local_id_run = UUID(start(local_game)['runId'])
    data['rates']['local'][local_id] = 13
    data = service.update(data)
    local_game[1].abandon(w['account'], local_id_run)
    slot = w['slot']
    runs.register_server(slot.server_id, slot.secret, ServerRegistration(release, 3, 'udp-loopback', None, 1))
    pending = runs.assign(w['account'], respond_async=True, request_key=uuid4())
    data['rates']['dedicated'][release] = 20
    service.update(data)
    with w['db'].transaction() as db:
        assert db.get(Run, local_id_run).reward_per_church_level == 12
        assert db.get(Run, UUID(pending['runId'])).reward_per_church_level == 17
