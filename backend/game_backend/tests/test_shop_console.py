from concurrent.futures import ThreadPoolExecutor

from vatican_backend.application.ports import Principal
from .support import FakeAuth
from .test_currency_shop import HEADERS, shop, gift_game, xp_game, purchase, complete

URL = '/v1/shop-console/config'


def test_console_permissions_versions_and_updated_shop(shop, monkeypatch):
    client = shop['client']
    assert client.get(URL).status_code == 401
    assert client.get(URL, headers=HEADERS).status_code == 403
    original = FakeAuth.authenticate

    def authenticate(self, token):
        if token == 'editor':
            return Principal(self.account_id, False, ('ADMIN',))
        return original(self, token)

    monkeypatch.setattr(FakeAuth, 'authenticate', authenticate)
    editor = {'Authorization': 'Bearer editor'}
    data = client.get(URL, headers=editor).json()
    assert data['version'] == 2
    assert client.put(URL, json=data, headers=HEADERS).status_code == 403
    assert client.put(URL, json={**data, 'testGems': 0}, headers=editor).status_code == 422
    weapon = data['weaponCase']
    weapon['drops'][0]['weapon'] = 'fake'
    assert client.put(URL, json=data, headers=editor).status_code == 422
    weapon['drops'][0]['weapon'] = 'sword.rare'
    weapon['price'] = 17
    weapon['pityThreshold'] = 3
    weapon['drops'][0]['weight'] = 7
    data['testGems'] = 125
    with ThreadPoolExecutor(max_workers=2) as pool:
        responses = list(pool.map(lambda _: client.put(URL, json=data, headers=editor), range(2)))
    assert sorted(r.status_code for r in responses) == [200, 409]
    shop['cases'].register_shop()
    assert client.get(URL, headers=editor).json() == {**data, 'version': 3}
    assert purchase(shop, 'weapon').json()['status'] == 'REJECTED'
    shop['offers'] = {o['kind']: o for o in client.get('/v1/currency-shop', headers=HEADERS).json()['offers']}
    offer = shop['offers']['weapon']
    assert offer['price'] == 17 and offer['pityThreshold'] == 3
    assert offer['rarityWeights'][0]['weight'] == 15
    assert complete(shop, 'gems')['status'] == 'COMPLETED'
    assert complete(shop, 'weapon')['status'] == 'COMPLETED'
    money = shop['wallet'].balance(shop['account'])['balances']
    assert next(b['balance'] for b in money if b['currencyId'] == 'GEMS') == 108
