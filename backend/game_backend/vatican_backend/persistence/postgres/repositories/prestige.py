from sqlalchemy import delete,select,func,Numeric,cast,union_all
from uuid import NAMESPACE_URL, uuid5
from ..tables import RulesetLimit
from sqlalchemy.dialects.postgresql import insert
from ..tables import (PrestigeConfiguration,PrestigePurchase,PrestigeUpgradeDefinition,PrestigeUpgradeType,
    PlayerPrestigeUpgrade,Ruleset,OutboxMessage,PrestigeReset)
from ....application.catalog import RulesetStatus
from ....application.errors import ApplicationError
from ....domain.prestige import PAYMENT_EVENT,REFUND_EVENT,PurchaseStatus,payment_id,refund_id,bonuses


class PrestigeRepository:
    def __init__(self,session):self.session=session

    def configuration(self,ruleset):
        row=self.session.get(PrestigeConfiguration,ruleset)
        rules=self.session.get(Ruleset,ruleset)
        return row.snapshot if row and rules.status==RulesetStatus.PUBLISHED else None

    @staticmethod
    def _series(seed):
        return 'prestige-live-' + uuid5(NAMESPACE_URL, 'vatican/prestige/' + seed).hex

    def active_rules(self, seed, *, lock=False):
        if not seed:
            return seed, 0
        if lock:
            self.session.execute(select(func.pg_advisory_xact_lock(func.hashtextextended('prestige.configuration',0))))
        row = self.session.execute(select(Ruleset.id, Ruleset.version)
            .join(PrestigeConfiguration, PrestigeConfiguration.ruleset_id == Ruleset.id)
            .where(Ruleset.code == self._series(seed), Ruleset.status == RulesetStatus.PUBLISHED)
            .order_by(Ruleset.version.desc()).limit(1)).first()
        return (row.id, row.version) if row else (seed, 0)

    def limits(self, ruleset):
        return {(r.rule_key, r.target_key): int(r.maximum) for r in self.session.scalars(
            select(RulesetLimit).where(RulesetLimit.ruleset_id == ruleset,
                RulesetLimit.rule_key.in_(('prestige.disabled', 'prestige.local', 'prestige.dedicated'))))}

    def protected_bonuses(self):
        # Take one snapshot so that settlement cannot move a purchase between the two reads.
        owned = select(PlayerPrestigeUpgrade.code, PlayerPrestigeUpgrade.level,
            PlayerPrestigeUpgrade.bonus_snapshot['modifierValue'].astext.label('bonus')).where(
                PlayerPrestigeUpgrade.bonus_snapshot.is_not(None))
        pending = select(PrestigePurchase.code, PrestigePurchase.to_level,
            PrestigePurchase.snapshot['modifierValue'].astext).where(PrestigePurchase.status == PurchaseStatus.PENDING)
        rows = union_all(owned, pending).subquery().c
        return {(code, level): amount for code, level, amount in self.session.execute(
            select(rows.code, rows.level, func.max(cast(rows.bonus, Numeric))).group_by(rows.code, rows.level))}

    def publish_live(self, seed, version, rules, limits):
        key = rules.snapshot()['rulesetId']
        if not self.publish(rules, series=self._series(seed), version=version):
            raise ApplicationError(409, 'Prestige version exists')
        for (name, target), value in limits.items():
            self.session.add(RulesetLimit(ruleset_id=key, rule_key=name, target_key=target, minimum=value, maximum=value))

    def publish(self,rules, *, series=None, version=1):
        value=rules.snapshot();key=value['rulesetId']
        self.session.execute(select(func.pg_advisory_xact_lock(func.hashtextextended('prestige.configuration',0))))
        prior=self.session.get(PrestigeConfiguration,key)
        if prior:
            if prior.snapshot!=value:raise ApplicationError(409,'Prestige configuration is immutable')
            return False
        old=list(self.session.scalars(select(PrestigeUpgradeDefinition)))
        for item in value['upgrades']:
            for row in old:
                if ((row.code==item['code']) != ((row.target,row.stat)==(item['target'],item['stat']))):
                    raise ApplicationError(409,'Prestige code and bonus target cannot be reassigned')
            self.session.execute(insert(PrestigeUpgradeType).values(code=item['code']).on_conflict_do_nothing())
        self.session.execute(insert(Ruleset).values(id=key,code=series or key,version=version,status=RulesetStatus.PUBLISHED).on_conflict_do_nothing())
        if self.session.get(Ruleset,key).status!=RulesetStatus.PUBLISHED:raise ApplicationError(409,'Ruleset is not published')
        # Existing historical definitions are preserved, rather than silently replaced.
        existing=list(self.session.scalars(select(PrestigeUpgradeDefinition).where(PrestigeUpgradeDefinition.ruleset_id==key)))
        if existing:raise ApplicationError(409,'Legacy prestige definitions require explicit reconciliation')
        self.session.add(PrestigeConfiguration(ruleset_id=key,snapshot=value))
        for item in value['upgrades']:
            for level in item['levels']:
                self.session.add(PrestigeUpgradeDefinition(ruleset_id=key,code=item['code'],level=level['level'],
                    target=item['target'],stat=item['stat'],modifier_value=level['modifierValue'],cost=level['cost']))
        return True

    def progress(self,account,code):return self.session.get(PlayerPrestigeUpgrade,(account,code))

    def snapshot(self,account):
        rows=self.session.scalars(select(PlayerPrestigeUpgrade).where(PlayerPrestigeUpgrade.account_id==account).order_by(PlayerPrestigeUpgrade.code))
        return bonuses([r.bonus_snapshot for r in rows if r.bonus_snapshot is not None])

    def legacy(self,account):
        rows=self.session.scalars(select(PlayerPrestigeUpgrade).where(PlayerPrestigeUpgrade.account_id==account,
            PlayerPrestigeUpgrade.bonus_snapshot.is_(None)).order_by(PlayerPrestigeUpgrade.code))
        return [{'code':r.code,'level':r.level} for r in rows]

    def by_request(self,account,key):
        return self.session.scalar(select(PrestigePurchase).where(PrestigePurchase.account_id==account,PrestigePurchase.request_key==key))

    def purchase(self,account,identity):
        return self.session.scalar(select(PrestigePurchase).where(PrestigePurchase.id==identity,PrestigePurchase.account_id==account))

    def active(self,account):
        return self.session.scalar(select(PrestigePurchase).where(PrestigePurchase.account_id==account,PrestigePurchase.status==PurchaseStatus.PENDING))

    def create(self,identity,account,key,ruleset,code,before,plan):
        message=payment_id(identity)
        payload={'accountId':str(account),'purchaseId':str(identity),'code':code,'rulesetId':ruleset,
            'fromLevel':before,'toLevel':before+1,'amount':plan['cost'],'currencyId':'PRESTIGE'}
        self.session.add(OutboxMessage(id=message,destination='wallet',event_name=PAYMENT_EVENT,schema_version=1,
            aggregate_id=identity,payload=payload))
        self.session.flush()
        row=PrestigePurchase(id=identity,account_id=account,request_key=key,ruleset_id=ruleset,code=code,
            from_level=before,to_level=before+1,snapshot=plan,status=PurchaseStatus.PENDING,payment_message_id=message)
        self.session.add(row);return row

    def payment(self,purchase):return self.session.get(OutboxMessage,purchase.payment_message_id)

    def apply(self,account,plan,at):
        row=self.progress(account,plan['code'])
        if row is None:
            row=PlayerPrestigeUpgrade(account_id=account,code=plan['code'],level=plan['level'],bonus_snapshot=plan,updated_at=at)
            self.session.add(row)
        else:row.level=plan['level'];row.bonus_snapshot=plan;row.updated_at=at

    def refundable_purchases(self, account):
        return list(self.session.scalars(select(PrestigePurchase).where(
            PrestigePurchase.account_id == account, PrestigePurchase.status == PurchaseStatus.COMPLETED,
            PrestigePurchase.reset_id.is_(None)).order_by(PrestigePurchase.code, PrestigePurchase.to_level)))

    def reset_by_request(self, account, key):
        return self.session.scalar(select(PrestigeReset).where(
            PrestigeReset.account_id == account, PrestigeReset.request_key == key))

    def reset(self, account, identity):
        return self.session.scalar(select(PrestigeReset).where(
            PrestigeReset.account_id == account, PrestigeReset.id == identity))

    def active_reset(self, account):
        return self.session.scalar(select(PrestigeReset).where(
            PrestigeReset.account_id == account, PrestigeReset.status == PurchaseStatus.PENDING))

    def create_reset(self, identity, account, key, quote, purchase_ids):
        message_id = refund_id(identity)
        payload = {'accountId': str(account), 'resetId': str(identity), 'purchaseIds': purchase_ids,
                   'amount': quote['amount'], 'currencyId': 'PRESTIGE'}
        self.session.add(OutboxMessage(id=message_id, destination='wallet', event_name=REFUND_EVENT,
                                      schema_version=1, aggregate_id=identity, payload=payload))
        self.session.flush()
        row = PrestigeReset(id=identity, account_id=account, request_key=key, revision=quote['revision'],
                            refund_message_id=message_id, status=PurchaseStatus.PENDING)
        self.session.add(row)
        return row

    def refund(self, reset):
        return self.session.get(OutboxMessage, reset.refund_message_id)

    def apply_reset(self, reset, purchases):
        for purchase in purchases:
            purchase.reset_id = reset.id
        self.session.execute(delete(PlayerPrestigeUpgrade).where(PlayerPrestigeUpgrade.account_id == reset.account_id))
