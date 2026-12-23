"""Build immutable, versioned case definitions from the server shop configuration."""
from pathlib import Path
from uuid import NAMESPACE_URL, uuid5

from pydantic import BaseModel, ConfigDict, Field

from ..domain.cases import CaseRules


class Config(BaseModel):
    model_config = ConfigDict(extra='forbid', strict=True)


class Pack(Config):
    price: int = Field(gt=0, le=2_147_483_647)
    quantity: int = Field(gt=0, le=2_147_483_647)


class WeaponDrop(Config):
    weapon: str
    rarity: str
    weight: int = Field(gt=0, le=1_000_000)


class WeaponCase(Config):
    price: int = Field(gt=0, le=2_147_483_647)
    pityThreshold: int = Field(ge=1, le=1_000_000)
    guaranteedRarity: str
    drops: list[WeaponDrop] = Field(min_length=1, max_length=1000)


class CurrencyShop(Config):
    version: int = Field(ge=1, le=2_147_483_647)
    testGems: int = Field(gt=0, le=2_147_483_647)
    prestige: Pack
    energy: Pack
    weaponCase: WeaponCase


def load_currency_shop():
    path = Path(__file__).resolve().parents[2] / 'currency-shop.json'
    return build_offers(CurrencyShop.model_validate_json(path.read_bytes()))


def build_offers(shop: CurrencyShop):
    version = f'currency-shop-v{shop.version}'
    weapon = shop.weaponCase

    def offer(kind, price, rewards, pity=1, guarantee='FIXED'):
        code = 'shop.' + kind
        identity = uuid5(NAMESPACE_URL, f'vatican/{version}/{code}')
        drops = []
        for index, (category, ref, quantity, rarity, weight) in enumerate(rewards):
            item = dict(itemIndex=0, rewardType=category, rewardRef=ref, quantity=quantity)
            bundle = dict(schemaVersion=1, bundleId=str(uuid5(identity, str(index))), items=[item])
            drops.append(dict(entryIndex=index, rarity=rarity, weight=weight, reward=bundle))
        return CaseRules.parse(dict(schemaVersion=1, caseId=str(identity), code=code, rulesetId=version,
            priceCurrency='GEMS', price=price, pityThreshold=pity, guaranteedRarity=guarantee, drops=drops))

    return (
        offer('gems', 0, [('CURRENCY', 'GEMS', shop.testGems, 'FIXED', 1)]),
        offer('prestige', shop.prestige.price, [('CURRENCY', 'PRESTIGE', shop.prestige.quantity, 'FIXED', 1)]),
        offer('energy', shop.energy.price, [('ENERGY', 'ENERGY', shop.energy.quantity, 'FIXED', 1)]),
        offer('weapon', weapon.price, [('WEAPON', d.weapon, 1, d.rarity, d.weight) for d in weapon.drops],
              weapon.pityThreshold, weapon.guaranteedRarity),
    )
