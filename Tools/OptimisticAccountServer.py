import json
import threading
import time
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

AccountIdentity = str(uuid.uuid4())
Configurations = json.loads(Path('Assets/Resources/DevelopmentWeapons.json').read_text(encoding='utf-8-sig'))['Configurations'][:3]
for Configuration in Configurations:
    Configuration['ImageUrl'] = ''
    Configuration['IconUrl'] = ''
State = dict(balance=500, crystals=100, revision=1, energy=50, level=0, posts=0, lost=False,
             profile=dict(accountId=AccountIdentity, version=1, displayName='Verification', avatarAssetKey=''),
             weapons=[dict(InstanceId='starter', ConfigurationId=Configurations[0]['Id'], Level=1, Experience=0)],
             loadout=['starter'], operations={})
Gate = threading.Lock()
EnergyIdentity = str(uuid.uuid4())
ExchangeIdentity = str(uuid.uuid4())


def Inventory():
    return dict(Configurations=Configurations, Weapons=State['weapons'], Loadout=State['loadout'], Revision=State['revision'])


def Prestige():
    Levels = [dict(level=Index, cost=Index * 100, modifierValue=str(Index * 0.05)) for Index in range(1, 4)]
    return dict(rulesetId='verification', available=True, upgrades=[dict(code='hero.move_speed', target='HERO',
        stat='MOVE_SPEED', currentLevel=State['level'], maxLevel=3, levels=Levels,
        nextLevel=next((Level for Level in Levels if Level['level'] == State['level'] + 1), None))],
        bonuses=dict(upgrades=[]))


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *Arguments):
        pass

    def Reply(self, Payload, Status=200):
        Data = json.dumps(Payload).encode()
        self.send_response(Status)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(Data)))
        self.end_headers()
        try:
            self.wfile.write(Data)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass

    def do_GET(self):
        with Gate:
            if self.path == '/__test':
                self.Reply(State)
            elif self.path == '/v1/profile':
                self.Reply(State['profile'])
            elif self.path == '/v1/profile/avatars':
                self.Reply(dict(avatars=[dict(assetKey='avatar-one', title='Avatar', symbol='Profile')]))
            elif self.path == '/v1/weapons':
                self.Reply(Inventory())
            elif self.path == '/v1/wallet':
                self.Reply(dict(accountId=AccountIdentity, currencyId='PRESTIGE', balance=State['balance'],
                    revision=State['revision'], balances=[dict(currencyId='GEMS', balance=State['crystals'], revision=State['revision'])]))
            elif self.path == '/v1/energy':
                self.Reply(dict(accountId=AccountIdentity, currentEnergy=State['energy'], stateVersion=State['revision'], maxEnergy=50, runCost=10))
            elif self.path == '/v1/progression':
                self.Reply(dict(accountId=AccountIdentity, currentLevel=1))
            elif self.path == '/v1/shop':
                self.Reply(dict(version='verification', currencyId='prestige', configurations=Configurations,
                    offers=[dict(id='spear', weaponConfigurationId=Configurations[1]['Id'], title='Spear', price=150,
                                 currencyId='prestige', available=True)]))
            elif self.path == '/v1/currency-shop':
                self.Reply(dict(offers=[dict(caseId=EnergyIdentity, kind='energy', price=10, quantity=25),
                                       dict(caseId=ExchangeIdentity, kind='prestige', price=20, quantity=200)]))
            elif self.path == '/v1/prestige-upgrades':
                self.Reply(Prestige())
            else:
                self.Reply(dict(code='NotFound'), 404)

    def do_PUT(self):
        self.do_POST()

    def do_POST(self):
        Body = json.loads(self.rfile.read(int(self.headers.get('Content-Length', 0))) or '{}')
        time.sleep(0.35)
        with Gate:
            Identity = Body.get('requestKey', Body.get('operationId', 'profile-' + str(Body.get('expectedVersion'))))
            if Identity in State['operations']:
                self.Reply(State['operations'][Identity])
                return
            State['posts'] += 1
            if self.path == '/v1/purchases':
                WeaponIdentity = str(uuid.uuid4())
                State['balance'] -= 150
                State['weapons'].append(dict(InstanceId=WeaponIdentity, ConfigurationId=Configurations[1]['Id'], Level=1))
                Result = dict(operationId=Identity, offerId=Body['offerId'], status='Completed', currencyId='PRESTIGE',
                    chargedAmount=150, grantedWeaponInstanceIds=[WeaponIdentity], inventoryRevision=State['revision'] + 1)
            elif self.path == '/v1/prestige-upgrades/purchases':
                Reject = Body['expectedLevel'] == 1
                Result = dict(requestKey=Identity, purchaseId=Identity, rulesetId='verification', code=Body['code'],
                    fromLevel=Body['expectedLevel'], toLevel=Body['expectedLevel'] + 1,
                    currencyId='PRESTIGE', status='REJECTED' if Reject else 'COMPLETED')
                if not Reject:
                    State['balance'] -= 100
                    State['level'] += 1
            elif self.path.startswith('/v1/cases/'):
                CaseIdentity = self.path.split('/')[3]
                Quantity = 200
                if CaseIdentity == EnergyIdentity:
                    Quantity = 25
                    State['energy'] += 25
                    State['crystals'] -= 10
                else:
                    State['balance'] += 200
                    State['crystals'] -= 20
                Result = dict(requestKey=Identity, openingId=Identity, caseId=CaseIdentity, paymentMode='WALLET',
                    status='COMPLETED', paymentReceipt=dict(outcome='APPLIED'),
                    lines=[dict(status='COMPLETED', quantity=Quantity, rewardType='ENERGY' if CaseIdentity == EnergyIdentity else 'CURRENCY', rewardRef='PRESTIGE')])
            elif self.path == '/v1/profile':
                if Body['displayName'] == 'Conflict':
                    self.Reply(dict(code='DisplayNameTaken'), 409)
                    return
                State['profile'].update(displayName=Body['displayName'], avatarAssetKey=Body.get('avatarAssetKey'),
                    version=State['profile']['version'] + 1)
                Result = State['profile'].copy()
            elif self.path == '/v1/weapons/loadout':
                if not all(any(Weapon['InstanceId'] == Selection for Weapon in State['weapons']) for Selection in Body['InstanceIds']):
                    self.Reply(dict(code='InvalidSelection'), 422)
                    return
                State['loadout'] = Body['InstanceIds']
                Result = Inventory()
            else:
                self.Reply(dict(code='NotFound'), 404)
                return
            State['revision'] += 1
            State['operations'][Identity] = Result
            if self.path == '/v1/purchases' and not State['lost']:
                State['lost'] = True
                self.Reply(dict(code='Unavailable'), 503)
                return
            self.Reply(Result)


ThreadingHTTPServer(('127.0.0.1', 9278), Handler).serve_forever()
