import json
from uuid import uuid4

import pytest

from vatican_backend.bootstrap.settings import Settings


@pytest.fixture(autouse=True)
def Environment(monkeypatch):
    for Key in ("AUTH", "WALLET", "INVENTORY", "RATING"):
        monkeypatch.setenv("VD_" + Key + "_TRANSPORT", "http")
    monkeypatch.setenv("VD_INVENTORY_READ_TRANSPORT", "http")


@pytest.mark.parametrize("Address", ["", "wss://sacura-test.duckdns.org/vatican-game/", "ws://127.0.0.1:7979/"])
def test_browser_endpoint_keeps_native_transport(monkeypatch, Address):
    monkeypatch.setenv("VD_DATABASE_URL", "postgresql://localhost/test")
    monkeypatch.setenv("VD_SERVER_POOL_JSON", json.dumps([{
        "serverId": str(uuid4()), "host": "89.37.185.93", "port": 7979, "secret": "s" * 32,
        "transport": "dtls", "certificateName": "game.example.org", "webSocketUrl": Address,
    }]))
    Slot = next(iter(Settings.from_environment().servers.values()))
    assert Slot.web_socket_url == Address
    assert Slot.transport == "dtls" and Slot.port == 7979


@pytest.mark.parametrize("Address", [
    "ws://game.example.org/", "https://game.example.org/", "wss://user:password@game.example.org/",
    "wss://game.example.org/?token=secret", "wss://game.example.org/#secret", "wss://game.example.org:70000/",
    "wss://game.example.org/" + "x" * 121,
])
def test_browser_endpoint_rejects_untrusted_configuration(monkeypatch, Address):
    monkeypatch.setenv("VD_DATABASE_URL", "postgresql://localhost/test")
    monkeypatch.setenv("VD_SERVER_POOL_JSON", json.dumps([{
        "serverId": str(uuid4()), "host": "127.0.0.1", "port": 7979, "secret": "s" * 32,
        "webSocketUrl": Address,
    }]))
    with pytest.raises(ValueError):
        Settings.from_environment()
