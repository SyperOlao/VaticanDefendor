import secrets
from uuid import UUID, uuid4
from ..domain.cases import CaseRules, OpeningStatus, PaymentMode, CASE_CONSUME, CASE_PAYMENT, CASE_REWARD, seeded_randbelow
from ..domain.clock import Clock, UtcClock
from ..domain.analytics import CASE_ANALYTICS_EVENT
from ..domain.level_rewards import RewardType, GrantStatus
from .catalog import GameErrorCode
from .energy import EnergyService
from .errors import ApplicationError
from .ports import Principal, UnitOfWorkFactory


class CaseUseCases:
    def __init__(self, uow: UnitOfWorkFactory, energy: EnergyService, clock: Clock | None = None, randbelow=None, *,
                 shop: tuple[CaseRules, ...] = (), test_accounts=frozenset(), test_price_usd: int = 10):
        self.uow, self.energy, self.clock = uow, energy, clock or UtcClock()
        self.randbelow = randbelow
        self.shop = {rules.id: rules for rules in shop}
        self.test_accounts = test_accounts
        self.test_price_usd = test_price_usd
        self._cached_shop = None

    def register_shop(self):
        if not self.shop:
            return
        with self.uow() as work:
            # A console publication can already own the new seed's version number.
            current = work.cases.latest_shop(lock=True)
            seed = next(iter(self.shop.values())).ruleset_id
            if current and (len(current), current) >= (len(seed), seed):
                return
            work.cases.publish_shop(tuple(self.shop.values()))

    def _active_shop(self, work, *, lock=False):
        if not self.shop:
            return {}
        version = work.cases.latest_shop(lock=lock)
        if not version:
            return self.shop
        cached = self._cached_shop
        if cached and cached[0] == version:
            return cached[1]
        rows = {r.code: r for r in work.cases.shop_definitions(version)}
        ordered = [rows[r.code] for r in self.shop.values()]
        offers = {r.id: r for r in ordered}
        self._cached_shop = (version, offers)
        return offers

    def current_offers(self):
        with self.uow() as work:
            return tuple(self._active_shop(work).values())

    def update_shop(self, expected, offers):
        with self.uow() as work:
            current = self._active_shop(work, lock=True)
            if not current or next(iter(current.values())).ruleset_id != f'currency-shop-v{expected}':
                raise ApplicationError(409, 'Shop version changed')
            rarities = ('COMMON', 'RARE', 'EPIC', 'LEGENDARY')
            allowed = {w['Id']: rarities[w['Rarity']] for w in work.weapons.definitions()}
            weapon = next(r for r in offers if r.code == 'shop.weapon')
            seen = set()
            for drop in weapon.drops:
                ref = drop.plan.items[0].reward_ref
                if ref in seen or allowed.get(ref) != drop.rarity:
                    raise ApplicationError(422, 'Invalid weapon configuration')
                seen.add(ref)
            work.cases.publish_shop(offers)

    def _can_top_up_gems(self, principal: Principal) -> bool:
        return principal.account_id in self.test_accounts or (
            not principal.is_guest and 'ADMIN' in principal.roles)

    def currency_shop(self, principal: Principal):
        offers = []
        for rules in self.current_offers():
            if rules.code == 'shop.gems' and not self._can_top_up_gems(principal):
                continue
            offer = dict(caseId=str(rules.id), kind=rules.code.removeprefix('shop.'), price=rules.price,
                         quantity=rules.drops[0].plan.items[0].quantity)
            if rules.code == 'shop.gems':
                offer['testPriceUsd'] = self.test_price_usd
            elif rules.code == 'shop.weapon':
                weights = {}
                for drop in rules.drops:
                    weights[drop.rarity] = weights.get(drop.rarity, 0) + drop.weight
                offer.update(rarityWeights=[dict(rarity=k, weight=v) for k, v in weights.items()],
                             pityThreshold=rules.pity_threshold, guaranteedRarity=rules.guaranteed_rarity)
            offers.append(offer)
        return {'offers': offers}

    @staticmethod
    def _lock(work, account_id):
        if work.profiles.get(account_id,lock=True) is None:
            raise ApplicationError(404,'Profile not found')

    def _response(self, work, opening, replayed=False):
        lines = work.cases.grants(opening.id)
        partial = any(line['status']==GrantStatus.COMPLETED for line in lines)
        analytics=work.messages.analytics_delivery(opening.id,CASE_ANALYTICS_EVENT)
        result = opening.result or None
        if opening.case_code == 'shop.weapon' and opening.status == OpeningStatus.COMPLETED and opening.snapshot and result:
            # Preview the paid version, even if a replay happens after a shop update.
            pool = [item['rewardRef'] for drop in opening.snapshot['drops']
                    if not result['guaranteedTriggered'] or drop['rarity'] == opening.snapshot['guaranteedRarity']
                    for item in drop['reward']['items'] if item['rewardType'] == 'WEAPON']
            result = {**result, 'weaponPool': pool}
        return {'analyticsStatus':analytics['status'],'analytics':analytics,'openingId':str(opening.id),'caseId':str(opening.case_id),'caseCode':opening.case_code,
            'requestKey':str(opening.request_key),'paymentMode':opening.payment_mode,'status':opening.status,
            'deliveryStatus':'REVIEW' if opening.status==OpeningStatus.REVIEW else 'PARTIAL' if partial and opening.status==OpeningStatus.PENDING else opening.status,
            'requiresReview':opening.status==OpeningStatus.REVIEW,'paymentMessageId':str(opening.payment_message_id) if opening.payment_message_id else None,
            'paymentReceipt':opening.payment_receipt,'result':result,'lines':lines,
            'completedAt':opening.completed_at.isoformat() if opening.completed_at else None,'replayed':replayed}

    def catalog(self, limit=50, offset=0):
        if type(limit) is not int or not 1 <= limit <= 100 or type(offset) is not int or not 0 <= offset <= 100000:
            raise ApplicationError(422,'Invalid case page')
        with self.uow() as work:
            weapon_id = next((r.id for r in self._active_shop(work).values() if r.code == 'shop.weapon'), None)
            return {'cases':work.cases.catalog(limit, offset, weapon_id),'limit':limit,'offset':offset}

    def get(self, account_id, opening_id):
        with self.uow() as work:
            self._lock(work,account_id)
            opening = work.cases.opening(account_id,opening_id)
            if opening is None:
                raise ApplicationError(404,'Case opening not found')
            return self._response(work,opening)

    def open(self, principal: Principal, case_id, request_key, payment_mode=PaymentMode.INVENTORY):
        account_id = principal.account_id
        if not isinstance(request_key,UUID) or not isinstance(case_id,UUID) or not isinstance(payment_mode,str) or payment_mode not in set(PaymentMode):
            raise ApplicationError(422,'Invalid case opening request')
        with self.uow() as work:
            self._lock(work,account_id)
            prior = work.cases.by_request(account_id,request_key)
            if prior:
                if prior.case_id != case_id or prior.payment_mode != payment_mode:
                    raise ApplicationError(409,'Case opening request payload changed')
                return self._response(work,prior,True)
            try:
                rules = work.cases.definition(case_id)
            except ValueError:
                raise ApplicationError(422,'Case configuration is invalid') from None
            if rules is None:
                raise ApplicationError(404,'Published case not found')
            shop_offer = rules.ruleset_id.startswith('currency-shop-v')
            if shop_offer:
                reason = None
                if (self._active_shop(work).get(case_id) != rules or payment_mode != PaymentMode.WALLET
                        or rules.code == 'shop.gems' and not self._can_top_up_gems(principal)):
                    reason = 'OfferUnavailable'
                elif work.cases.active(account_id, rules.code):
                    reason = 'PurchasePending'
                if reason:
                    work.cases.decline_shop(account_id, request_key, rules, payment_mode, reason, self.clock.now())
                    return self._response(work, work.cases.by_request(account_id, request_key))
            if not all(work.level_rewards.validate_references(d.plan.items) for d in rules.drops):
                raise ApplicationError(422,'Case reward content is unavailable')
            if any(line.reward_type in (RewardType.ENERGY,RewardType.EFFECT) for d in rules.drops for line in d.plan.items):
                # Verify local rules before any remote debit. They may later become unavailable;
                # a successful debit then remains resumable via the same frozen operation.
                try:
                    self.energy.refresh(work, account_id, self.clock.now())
                except ApplicationError as error:
                    if not shop_offer or error.code != GameErrorCode.ENERGY_RULES_UNAVAILABLE:
                        raise
                    work.cases.decline_shop(account_id, request_key, rules, payment_mode, error.code, self.clock.now())
                    return self._response(work, work.cases.by_request(account_id, request_key))
            if not shop_offer and work.cases.active(account_id,rules.code):
                raise ApplicationError(409,'Another opening of this case is still pending')
            opening_id = uuid4()
            payload = {'accountId':str(account_id),'openingId':str(opening_id),'caseCode':rules.code}
            if shop_offer and rules.code == 'shop.gems':
                # Only the authorized, published test pack skips the debit.
                work.cases.create(opening_id, account_id, request_key, rules, payment_mode,
                                  secrets.token_bytes(32), funded=True)
                opening = work.cases.opening(account_id, opening_id)
                self._grant(work, opening, {'outcome': 'APPLIED', 'amount': 0, 'test': True}, self.clock.now())
                return self._response(work, work.cases.opening(account_id, opening_id))
            if payment_mode == PaymentMode.INVENTORY:
                event, destination = CASE_CONSUME, 'inventory'
                payload['quantity'] = 1
            else:
                if rules.price <= 0:
                    raise ApplicationError(422,'This case has no wallet purchase price')
                event, destination = CASE_PAYMENT, 'wallet'
                payload.update(currencyId=rules.currency,amount=rules.price)
            work.messages.enqueue_case(opening_id,destination,event,payload)
            work.cases.create(opening_id,account_id,request_key,rules,payment_mode,secrets.token_bytes(32))
            return self._response(work,work.cases.opening(account_id,opening_id))

    def settle(self, work, message, receipt):
        """Called in the same transaction as the lease-guarded funding confirmation."""
        account, identity = UUID(message['payload']['accountId']), UUID(message['payload']['openingId'])
        self._lock(work,account)
        opening = work.cases.opening(account,identity)
        if opening is None or opening.result or opening.status in (OpeningStatus.COMPLETED,OpeningStatus.REJECTED):
            return
        at = self.clock.now()
        if receipt['outcome']=='REJECTED':
            work.cases.reject(identity,receipt,at)
            return
        self._grant(work, opening, receipt, at)

    def _grant(self, work, opening, receipt, at):
        account, identity = opening.account_id, opening.id
        rules = CaseRules.parse(opening.snapshot)
        before = work.cases.pity(account,rules.code)
        drop, after, guaranteed, roll, total = rules.draw(before,self.randbelow or (lambda upper: seeded_randbelow(opening.random_seed,upper)))
        work.cases.record_draw(identity,rules,drop,before,after,guaranteed,roll,total,receipt)
        for line in drop.plan.items:
            result, message_id = None, None
            payload = {'accountId':str(account),'openingId':str(identity),**line.response()}
            if line.reward_type == RewardType.ENERGY:
                result = self.energy.credit(work,account,line.quantity,at)
            elif line.reward_type == RewardType.EFFECT:
                effect = self.energy.grant_regen_effect(work,account,f'case-reward:{identity}:{line.item_index}',
                    line.effect.modifier_value,line.effect.duration_seconds,at)
                result = {**payload,'effectId':str(effect.id),'effectType':effect.effect_type,
                    'modifierValue':format(effect.modifier_value,'.6f'),'sourceKey':effect.source_key,
                    'startsAt':effect.starts_at.isoformat(),'expiresAt':effect.expires_at.isoformat()}
            else:
                destination = 'wallet' if line.reward_type==RewardType.CURRENCY else 'inventory'
                message_id = work.messages.enqueue_case(identity,destination,CASE_REWARD,payload,line.item_index)
            work.cases.add_grant(identity,drop.plan.bundle_id,line,message_id,result,at)
        work.cases.finalize(identity,at)


class PublishCase:
    def __init__(self, uow: UnitOfWorkFactory):
        self.uow = uow

    def execute(self, rules: CaseRules):
        rules = CaseRules.parse(rules.snapshot())
        with self.uow() as work:
            if not work.cases.publish(rules):
                raise ApplicationError(409,'Case version is immutable or referenced published content is unavailable')
