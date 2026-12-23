from concurrent.futures import ThreadPoolExecutor
from dataclasses import replace
from uuid import uuid4

import pytest
from fastapi.testclient import TestClient

from vatican_backend.application.ports import Principal
from vatican_wallet.bootstrap.settings import Settings as WalletSettings
from vatican_wallet.presentation.app import create_app as wallet_app
from .support import FakeAuth
from .test_cases import deliver, ready_again
from .test_level_rewards_lifecycle import balances, gift_game
from .test_progression_lifecycle import xp_game

HEADERS = {'Authorization': 'Bearer test-token'}


@pytest.fixture
def shop(gift_game):
    world = gift_game
    cases = world['client'].app.state.use_cases.cases
    world['cases'] = cases
    cases.test_accounts = frozenset([world['account']])
    cases.register_shop()  # A second API startup must preserve the same immutable definitions.
    catalog = world['client'].get('/v1/currency-shop', headers=HEADERS).json()['offers']
    world['offers'] = {offer['kind']: offer for offer in catalog}
    return world


def purchase(world, kind, key=None, **extra):
    offer = world['offers'][kind]
    return world['client'].post(f"/v1/cases/{offer['caseId']}/open", headers=HEADERS, json={
        'paymentMode': 'WALLET', 'requestKey': key or str(uuid4()), **extra})


def complete(world, kind):
    first = purchase(world, kind)
    assert first.status_code == 202
    deliver(world)
    result = purchase(world, kind, first.json()['requestKey']).json()
    assert result['replayed'] and result['openingId'] == first.json()['openingId']
    return result


def test_admin_topup_without_allowlist_rechecks_access_and_preserves_receipt(shop, monkeypatch, wallet_storage):
    shop['cases'].test_accounts = frozenset()
    principal = Principal(shop['account'], False, ('ADMIN',))
    monkeypatch.setattr(FakeAuth, 'authenticate', lambda self, token: principal)

    def offers():
        response = shop['client'].get('/v1/currency-shop', headers=HEADERS)
        return {offer['kind']: offer for offer in response.json()['offers']}

    pack = offers()['gems']
    assert pack == shop['offers']['gems'] and pack['price'] == 0
    assert pack['quantity'] == 250 and pack['testPriceUsd'] == 10
    assert purchase(shop, 'gems', testPriceUsd=1).status_code == 422
    result = complete(shop, 'gems')
    assert result['status'] == 'COMPLETED' and result['paymentReceipt']['amount'] == 0
    assert balances(shop)['GEMS'] == pack['quantity']

    principal = Principal(shop['account'], False)
    assert 'gems' not in offers()
    assert purchase(shop, 'gems').json()['paymentReceipt']['code'] == 'OfferUnavailable'
    replay = purchase(shop, 'gems', result['requestKey']).json()
    assert replay['replayed'] and replay['openingId'] == result['openingId']

    principal = Principal(shop['account'], True, ('ADMIN',))
    assert 'gems' not in offers()
    assert purchase(shop, 'gems').json()['paymentReceipt']['code'] == 'OfferUnavailable'
    deliver(shop)
    assert balances(shop)['GEMS'] == pack['quantity']

    # Open a fresh wallet API and database connection, as on a new login.
    settings = WalletSettings(wallet_storage[1], 's' * 40)
    with TestClient(wallet_app(settings, auth_gateway=FakeAuth(shop['account']))) as wallet:
        principal = Principal(shop['account'], False, ('ADMIN',))
        snapshot = wallet.get('/v1/wallet', headers=HEADERS).json()
        assert snapshot['accountId'] == str(shop['account']) and snapshot['balance'] == shop['balance_before']
        assert [row['balance'] for row in snapshot['balances'] if row['currencyId'] == 'GEMS'] == [250]
        principal = Principal(uuid4(), False)
        other = wallet.get('/v1/wallet', headers=HEADERS).json()
        assert not any(row['balance'] for row in other['balances'] if row['currencyId'] == 'GEMS')


def test_shop_test_account_and_persistent_denial(shop):
    client = shop['client']
    assert client.get('/v1/currency-shop').status_code == 401
    assert purchase(shop, 'gems', quantity=999).status_code == 422
    assert purchase(shop, 'weapon', price=0).status_code == 422
    shop['cases'].test_accounts = frozenset([uuid4()])
    assert 'gems' not in [r['kind'] for r in client.get('/v1/currency-shop', headers=HEADERS).json()['offers']]
    rejected = purchase(shop, 'gems').json()
    assert rejected['status'] == 'REJECTED' and rejected['paymentReceipt']['code'] == 'OfferUnavailable'
    shop['cases'].test_accounts = frozenset([shop['account']])
    assert purchase(shop, 'gems', rejected['requestKey']).json()['status'] == 'REJECTED'
    assert purchase(shop, 'gems', paymentMode='INVENTORY').json()['status'] == 'REJECTED'
    before = balances(shop)
    assert complete(shop, 'weapon')['paymentReceipt']['code'] == 'InsufficientFunds'
    assert balances(shop).get('GEMS', 0) == before.get('GEMS', 0) == 0
    assert len(shop['inventory'].get(shop['account'])['Weapons']) == shop['weapons_before']


def test_shop_replay_after_lost_credit_and_parallel_posts(shop):
    key = str(uuid4())
    with ThreadPoolExecutor(max_workers=4) as pool:
        results = list(pool.map(lambda _: purchase(shop, 'gems', key).json(), range(4)))
    assert len({r['openingId'] for r in results}) == 1
    assert purchase(shop, 'weapon', key).status_code == 409
    deliver(shop, lost='reward')
    ready_again(shop)
    deliver(shop)
    assert purchase(shop, 'gems', key).json()['status'] == 'COMPLETED'
    assert balances(shop)['GEMS'] == shop['offers']['gems']['quantity']


def test_shop_repeat_topups_exchange_overcap_and_weapon_loadout(shop):
    inventory = shop['inventory']
    account = shop['account']
    before = inventory.get(account)
    offers = shop['offers']
    assert set(offers) == {'gems', 'energy', 'prestige', 'weapon'}
    for _ in range(3):
        assert complete(shop, 'gems')['status'] == 'COMPLETED'
    gems = offers['gems']['quantity'] * 3
    assert balances(shop)['GEMS'] == gems
    assert complete(shop, 'prestige')['status'] == 'COMPLETED'
    assert balances(shop)['PRESTIGE'] == shop['balance_before'] + offers['prestige']['quantity']
    energy = shop['client'].get('/v1/energy', headers=HEADERS).json()
    assert complete(shop, 'energy')['status'] == 'COMPLETED'
    assert shop['client'].get('/v1/energy', headers=HEADERS).json()['currentEnergy'] == (
        energy['currentEnergy'] + offers['energy']['quantity'])
    result = complete(shop, 'weapon')
    line, = result['lines']
    instance, = line['receipt']['weaponInstanceIds']
    after = inventory.get(account)
    assert result['status'] == 'COMPLETED' and line['rewardType'] == 'WEAPON'
    rules = next(r for r in shop['cases'].shop.values() if r.code == 'shop.weapon')
    offer = offers['weapon']
    assert offer['pityThreshold'] == rules.pity_threshold and offer['guaranteedRarity'] == rules.guaranteed_rarity
    assert {row['rarity']: row['weight'] for row in offer['rarityWeights']} == {
        rarity: sum(d.weight for d in rules.drops if d.rarity == rarity) for rarity in {d.rarity for d in rules.drops}}
    assert result['result']['weaponPool'] == [d.plan.items[0].reward_ref for d in rules.drops]
    assert line['rewardRef'] in result['result']['weaponPool']
    assert any(w['InstanceId'] == instance and w['ConfigurationId'] == line['rewardRef'] for w in after['Weapons'])
    assert len(after['Weapons']) == len(before['Weapons']) + 1 and after['Loadout'] == before['Loadout']
    assert balances(shop)['GEMS'] == gems - sum(offer['price'] for offer in offers.values())


def test_shop_energy_unavailable_never_charges_or_leaves_an_unresolved_request(shop, monkeypatch):
    assert complete(shop, 'gems')['status'] == 'COMPLETED'
    before = balances(shop)
    monkeypatch.setattr(shop['cases'].energy, 'ruleset_id', '')
    denied = purchase(shop, 'energy').json()
    assert denied['status'] == 'REJECTED' and denied['paymentReceipt']['code'] == 'EnergyRulesUnavailable'
    deliver(shop)
    assert balances(shop) == before


def test_shop_version_change_preserves_paid_opening_and_hides_old_price(shop):
    cases = shop['cases']
    assert complete(shop, 'gems')['status'] == 'COMPLETED'
    opening = purchase(shop, 'weapon').json()
    deliver(shop, down='inventory')
    old = next(r for r in cases.shop.values() if r.code == 'shop.weapon')
    assert balances(shop)['GEMS'] == shop['offers']['gems']['quantity'] - old.price
    drops = tuple(replace(d, plan=replace(d.plan, bundle_id=uuid4())) for d in old.drops)
    new = replace(old, id=uuid4(), ruleset_id='currency-shop-vnext', price=old.price + 1, drops=drops)
    cases.shop = {new.id: new}
    cases.register_shop()
    visible = [r for r in cases.catalog()['cases'] if r['code'].startswith('shop.')]
    assert [(r['caseId'], r['price']) for r in visible] == [(str(new.id), new.price)]
    assert purchase(shop, 'weapon').json()['paymentReceipt']['code'] == 'OfferUnavailable'
    ready_again(shop)
    deliver(shop)
    replay = purchase(shop, 'weapon', opening['requestKey']).json()
    assert replay['status'] == 'COMPLETED' and replay['openingId'] == opening['openingId']
    assert len(shop['inventory'].get(shop['account'])['Weapons']) == shop['weapons_before'] + 1
    assert balances(shop)['GEMS'] == shop['offers']['gems']['quantity'] - old.price


def test_shop_case_guarantee_and_concurrent_intents(shop):
    shop['cases'].randbelow = lambda upper: 0
    for _ in range(3):
        assert complete(shop, 'gems')['status'] == 'COMPLETED'
    first = purchase(shop, 'weapon').json()
    conflict = purchase(shop, 'weapon').json()
    assert conflict['status'] == 'REJECTED' and conflict['paymentReceipt']['code'] == 'PurchasePending'
    deliver(shop)
    assert purchase(shop, 'weapon', conflict['requestKey']).json()['status'] == 'REJECTED'
    assert purchase(shop, 'weapon', first['requestKey']).json()['result']['rarity'] == 'RARE'
    for _ in range(3):
        assert complete(shop, 'weapon')['result']['rarity'] == 'RARE'
    final = complete(shop, 'weapon')
    assert final['result']['guaranteedTriggered'] and final['result']['rarity'] == 'EPIC'
    rules = next(r for r in shop['cases'].shop.values() if r.code == 'shop.weapon')
    assert final['result']['weaponPool'] == [d.plan.items[0].reward_ref for d in rules.drops if d.rarity == rules.guaranteed_rarity]
    assert len(shop['inventory'].get(shop['account'])['Weapons']) == shop['weapons_before'] + 5
