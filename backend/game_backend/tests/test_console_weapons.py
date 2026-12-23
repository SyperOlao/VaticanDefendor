from concurrent.futures import ThreadPoolExecutor
from copy import deepcopy
import json
from uuid import UUID, uuid4

import pytest

from vatican_backend.application.commands import ServerRegistration
from vatican_backend.application.ports import Principal
from vatican_backend.domain.weapon_stats import FIELDS
from vatican_backend.persistence.postgres.tables import Run
from .support import FakeAuth
from .test_local_runs import local_game, start

PATH = '/v1/shop-console/weapons'
PUBLIC = '/v1/weapon-configurations'
ADMIN = {'Authorization': 'Bearer editor'}
PLAYER = {'Authorization': 'Bearer test-token'}


@pytest.fixture
def editor(backend, monkeypatch):
    auth = FakeAuth.authenticate
    monkeypatch.setattr(FakeAuth, 'authenticate', lambda self, token:
        Principal(self.account_id, False, ('ADMIN',)) if token == 'editor' else auth(self, token))
    return backend[0]


def test_admin_weapons_atomic_validation(editor):
    body = {'version': 0, 'changes': {'sword.common': {'Damage': 92}}}
    assert editor.get(PATH).status_code == 401
    assert editor.get(PATH, headers=PLAYER).status_code == 403
    assert editor.put(PATH, headers=PLAYER, json=body).status_code == 403
    original = editor.get(PUBLIC).json()
    assert len(original) == 12
    settings = editor.get(PATH, headers=ADMIN).json()
    assert set(settings['weapons'][0]) - FIELDS == {'Id','Rarity','Name','ModelIndex','IconUrl','ImageUrl'}
    for field, value in [('AttackInterval',0),('Damage',-1),('HalfWidth',0),('DashRange',0),
                        ('DefenseDuration',0),('SpecialDuration',0),('SpecialCooldown',0),
                        ('DefenseAbility',1),('SpecialAbility',5),('SpeedPerLevel',0.1234567),
                        ('MaximumLevel',True),('ExperiencePerLevel',0),('ExperiencePerRun',-1),
                        ('MaximumLevel',1.5),('Id','new'),('Rarity',1),('ModelIndex',0),('Name','new')]:
        changes = {**body['changes'], 'axe.epic': {field:value}}
        assert editor.put(PATH, headers=ADMIN, json={**body, 'changes':changes}).status_code == 422, field
    assert editor.put(PATH, headers=ADMIN, json={'version':0,'changes':{'none':{'Damage':10}}}).status_code == 422
    assert editor.get(PATH, headers=ADMIN).json() == settings
    assert editor.get(PUBLIC).json() == original


def test_catalog_updates_survive_restart_and_conflicts(editor):
    original = {x['Id']:x for x in editor.get(PUBLIC).json()}
    patch = dict(Damage=22, AttackInterval=0.15, Range=4.5, DamagePerLevel=0.2, SpeedPerLevel=0.1,
                 MaximumLevel=30, ExperiencePerLevel=200, SpecialAbility=3, DefenseAbility=5, DefenseHealing=10)
    body = {'version':0,'changes':{'sword.common':patch, 'axe.rare':{'ExperiencePerRun':25}}}
    with ThreadPoolExecutor(max_workers=2) as pool:
        results = list(pool.map(lambda _: editor.put(PATH, headers=ADMIN, json=body), range(2)))
    assert sorted(r.status_code for r in results) == [200,409]
    saved = next(r.json() for r in results if r.status_code == 200)
    editor.app.state.use_cases.weapons.register_catalog()
    assert saved == editor.get(PATH, headers=ADMIN).json()
    rows = {x['Id']:x for x in editor.get(PUBLIC).json()}
    assert rows['sword.common'] == {**original['sword.common'],**patch,'ExperiencePerRun':100}
    assert rows['axe.rare'] == {**original['axe.rare'],'ExperiencePerRun':25}
    assert rows['spear.rare'] == original['spear.rare']
    assert editor.put(PATH, headers=ADMIN, json={'version':1,'changes':{'axe.rare':{'ExperiencePerRun':100}}}).status_code == 200
    updated = {x['Id']:x for x in editor.get(PUBLIC).json()}
    assert updated['axe.rare'] == original['axe.rare']
    assert updated['sword.common'] == rows['sword.common']


def high_level_snapshot(editor, service):
    original = service.inventory.snapshot
    def snapshot(account):
        data = deepcopy(original(account))
        data['Configurations'] = editor.get(PUBLIC).json()
        data['Weapons'][0]['Level'] = 12
        return data
    service.inventory.snapshot = snapshot
    editor.app.state.use_cases.weapons.update(0, {'sword.common':{'MaximumLevel':5, 'Damage':43}})


def test_dedicated_preserves_earned_levels_and_pinned_stats(editor, backend):
    runs = editor.app.state.use_cases.runs
    high_level_snapshot(editor, runs)
    slot = backend[2]
    runs.register_server(slot.server_id, slot.secret, ServerRegistration('sha256-test-release',3,'udp-loopback'))
    pending = runs.assign(UUID(editor.app.state.test_player['accountId']), respond_async=True, request_key=uuid4())
    editor.app.state.use_cases.weapons.update(1, {'sword.common':{'Damage':87}})
    data = json.loads(runs.server_assignment(slot.server_id,slot.secret)['weaponsJson'])
    sword = next(x for x in data['Configurations'] if x['Id']=='sword.common')
    assert sword['Damage'] == 43 and sword['MaximumLevel'] == 12
    with editor.app.state.database.transaction() as session:
        raw = session.get(Run, UUID(pending['runId'])).weapon_snapshot
        assert next(x for x in raw['Configurations'] if x['Id']=='sword.common')['MaximumLevel'] == 5


def test_local_preserves_earned_levels(editor, local_game):
    high_level_snapshot(editor, local_game[1])
    data = start(local_game)['weapons']
    assert next(x for x in data['Configurations'] if x['Id']=='sword.common')['MaximumLevel'] == 12
