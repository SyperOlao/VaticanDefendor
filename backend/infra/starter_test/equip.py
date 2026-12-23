"""Run inside inventory before the first profile read. Refuse existing unrelated inventories."""
import json
import sys
from uuid import UUID, uuid5

from vatican_inventory.persistence.postgres.database import Database, environment_url
from vatican_inventory.persistence.postgres.tables import InventoryState, OwnedWeapon, WeaponLoadout
from vatican_inventory.persistence.postgres.unit_of_work import UnitOfWork


def equip(work, row):
    account = UUID(row['accountId'])
    config = row['weapon']
    if config not in ('sword.common', 'spear.common') or not row['login'].startswith('vdtest'):
        raise ValueError('Unexpected starter')
    instance = uuid5(account, 'weapon.starter.' + config.split('.')[0])
    repo = work.repository
    repo.lock_player(account)
    existing = repo.owned(account)
    if existing:
        if not any(w.instance_id == instance and w.configuration_id == config for w in existing):
            raise ValueError('Refusing to overwrite an existing inventory')
        return
    if work.session.get(InventoryState, account) is not None:
        raise ValueError('Inventory already initialized')
    work.session.add(InventoryState(account_id=account))
    work.session.add(OwnedWeapon(instance_id=instance, account_id=account,
                                 configuration_id=config, grant_key='starter'))
    work.session.flush()
    work.session.add(WeaponLoadout(account_id=account, slot=0, instance_id=instance))
    work.session.flush()


if __name__ == '__main__':
    database = Database(environment_url('VD_INVENTORY'))
    with UnitOfWork(database) as transaction:
        for participant in json.load(sys.stdin)['participants']:
            equip(transaction, participant)
    database.close()
