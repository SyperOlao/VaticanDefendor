"""Private economy and weapon configuration, authenticated through the existing game login."""
import logging
from pathlib import Path

from dishka.integrations.fastapi import FromDishka, inject_sync
from fastapi import APIRouter, Request
from fastapi.responses import FileResponse, JSONResponse
from pydantic import BaseModel, ConfigDict, Field

from ..application.runs import RunUseCases
from ..application.prestige import PrestigeUseCases
from ..application.weapons import WeaponDefinitionsUseCases
from ..application.access import AuthenticatePlayer
from ..application.cases import CaseUseCases
from ..application.errors import ApplicationError
from ..bootstrap.currency_shop import CurrencyShop, build_offers

console = APIRouter(prefix='/v1/shop-console')
dist = Path(__file__).resolve().parents[2] / 'shop_console' / 'dist'
headers = {'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff',
           'Content-Security-Policy': "default-src 'self'; img-src 'self' blob: https: http:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'"}


@console.get('/')
@console.get('/app.js')
@console.get('/app.css')
def page(request: Request):
    # Only the three fixed public paths above are registered.
    name = request.url.path.rsplit('/', 1)[-1] or 'index.html'
    if name not in ('index.html', 'app.css', 'app.js') or not (dist / name).is_file():
        raise ApplicationError(404, 'Console not built')
    return FileResponse(dist / name, headers=headers)


def admin(request, access):
    user = access.identify(request.headers.get('authorization'))
    if user.is_guest or 'ADMIN' not in user.roles:
        raise ApplicationError(403, 'Administrator role required')
    return user.account_id


@console.get('/server-load')
@inject_sync
def server_load(request: Request, runs: FromDishka[RunUseCases], access: FromDishka[AuthenticatePlayer]):
    admin(request, access)
    snapshot = request.app.state.server_load
    if not snapshot:
        raise ApplicationError(503, 'Waiting for server metrics')
    return JSONResponse({**snapshot, 'slots': runs.pool_status()}, headers={'Cache-Control': 'no-store'})


def config(offers):
    by_code = {r.code: r for r in offers}
    case = by_code['shop.weapon']

    def pack(code):
        r = by_code[code]
        return dict(price=r.price, quantity=r.drops[0].plan.items[0].quantity)

    return CurrencyShop(version=int(case.ruleset_id.removeprefix('currency-shop-v')),
        testGems=pack('shop.gems')['quantity'], energy=pack('shop.energy'), prestige=pack('shop.prestige'),
        weaponCase=dict(price=case.price, pityThreshold=case.pity_threshold, guaranteedRarity=case.guaranteed_rarity,
            drops=[dict(weapon=d.plan.items[0].reward_ref, rarity=d.rarity, weight=d.weight) for d in case.drops]))


@console.get('/config')
@inject_sync
def read_config(request: Request, cases: FromDishka[CaseUseCases], access: FromDishka[AuthenticatePlayer]):
    admin(request, access)
    return config(cases.current_offers())


@console.put('/config')
@inject_sync
def publish_config(request: Request, body: CurrencyShop, cases: FromDishka[CaseUseCases],
                   access: FromDishka[AuthenticatePlayer]):
    actor = admin(request, access)
    if body.version >= 2_147_483_647:
        raise ApplicationError(422, 'Invalid version')
    updated = body.model_copy(update={'version': body.version + 1})
    try:
        offers = build_offers(updated)
    except ValueError:
        raise ApplicationError(422, 'Invalid shop settings') from None
    cases.update_shop(body.version, offers)
    logging.getLogger('uvicorn.error').info('Shop version %s published by %s', updated.version, actor)
    return updated


class PrestigeSettings(BaseModel):
    model_config = ConfigDict(extra='forbid', strict=True)
    schemaVersion: int
    rulesetId: str = Field(max_length=128)
    version: int = Field(ge=0, lt=2_147_483_647)
    upgrades: list[dict] = Field(min_length=1, max_length=8)
    disabled: list[str] = Field(max_length=8)
    rates: dict[str, dict[str, int]]


@console.get('/prestige')
@inject_sync
def read_prestige(request: Request, prestige: FromDishka[PrestigeUseCases], access: FromDishka[AuthenticatePlayer]):
    admin(request, access)
    return prestige.editor()


@console.put('/prestige')
@inject_sync
def publish_prestige(request: Request, body: PrestigeSettings, prestige: FromDishka[PrestigeUseCases],
                     access: FromDishka[AuthenticatePlayer]):
    actor = admin(request, access)
    updated = prestige.update(body.model_dump())
    logging.getLogger('uvicorn.error').info('Prestige rules %s published by %s', updated['rulesetId'], actor)
    return updated


class WeaponChanges(BaseModel):
    model_config = ConfigDict(extra='forbid', strict=True)
    version: int = Field(ge=0, lt=2_147_483_647)
    changes: dict[str, dict[str, int | float]] = Field(min_length=1, max_length=1000)


@console.get('/weapons')
@inject_sync
def read_weapons(request: Request, weapons: FromDishka[WeaponDefinitionsUseCases], access: FromDishka[AuthenticatePlayer]):
    admin(request, access)
    return weapons.editor()


@console.put('/weapons')
@inject_sync
def publish_weapons(request: Request, body: WeaponChanges, weapons: FromDishka[WeaponDefinitionsUseCases],
                    access: FromDishka[AuthenticatePlayer]):
    actor = admin(request, access)
    updated = weapons.update(body.version, body.changes)
    logging.getLogger('uvicorn.error').info('Weapon version %s published by %s for %s',
                                            updated['version'], actor, sorted(body.changes))
    return updated
