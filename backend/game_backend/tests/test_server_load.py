from datetime import datetime, timedelta, timezone

from vatican_backend.application.ports import Principal
from vatican_backend.persistence.postgres.tables import GameServer
from vatican_backend.server_load import cpu_percent, sample
from .support import FakeAuth, assigned_run, player_for, server_header

URL = '/v1/shop-console/server-load'


def test_linux_counters_and_missing_sources(tmp_path):
    (tmp_path / 'stat').write_text('cpu  10 0 20 60 5 0 0 5 2 0\n')
    (tmp_path / 'meminfo').write_text('MemTotal: 1024 kB\nMemAvailable: 256 kB\n')
    (tmp_path / 'uptime').write_text('90001.2 178100.0')
    (tmp_path / 'loadavg').write_text('1.10 0.80 0.61 2/300 25')
    counters, point, snapshot = sample(None, tmp_path)
    assert counters == (30, 100)
    assert point['cpu'] is None
    assert point['memory'] == 75
    assert snapshot['memory'] == {'total': 1048576, 'used': 786432}
    assert snapshot['load'] == [1.1, 0.8, 0.61]
    assert snapshot['uptime'] == 90001
    (tmp_path / 'stat').write_text('cpu  30 0 40 110 15 0 0 5 12 0\n')
    assert sample(counters, tmp_path)[1]['cpu'] == 40
    assert cpu_percent(counters, counters) is None
    assert cpu_percent(counters, (1, 5)) is None
    _, missing, partial = sample(counters, tmp_path / 'missing')
    assert missing['cpu'] is None and missing['memory'] is None
    assert partial['load'] is None and partial['uptime'] is None


def test_admin_load_and_slot_freshness(backend, monkeypatch):
    client, settings, slot = backend
    assert client.get(URL).status_code == 401
    assert client.get(URL, headers={'Authorization': 'Bearer test-token'}).status_code == 403
    original = FakeAuth.authenticate

    def authenticate(self, token):
        if token in ('editor', 'guest'):
            return Principal(self.account_id, token == 'guest', ('ADMIN',))
        return original(self, token)

    monkeypatch.setattr(FakeAuth, 'authenticate', authenticate)
    assert client.get(URL, headers={'Authorization': 'Bearer guest'}).status_code == 403
    auth = {'Authorization': 'Bearer editor'}
    assigned_run(client, slot, player_for(client))
    other = next(s for s in settings.servers.values() if s != slot)
    assert client.post(f'/internal/servers/{other.server_id}/ready', headers=server_header(other),
                       json={'contentReleaseId': 'sha256-test-release', 'protocolVersion': 3}).status_code == 200
    response = client.get(URL, headers=auth)
    assert response.status_code == 200
    assert response.headers['cache-control'] == 'no-store'
    assert response.json()['slots'] == {'total': 2, 'ready': 1, 'busy': 1, 'unavailable': 0}
    assert slot.secret not in response.text and str(slot.server_id) not in response.text
    assert 1 <= len(response.json()['history']) <= 61
    with client.app.state.database.transaction() as session:
        session.get(GameServer, slot.server_id).last_seen = datetime.now(timezone.utc) - timedelta(minutes=1)
    assert client.get(URL, headers=auth).json()['slots'] == {'total': 2, 'ready': 1, 'busy': 0, 'unavailable': 1}
