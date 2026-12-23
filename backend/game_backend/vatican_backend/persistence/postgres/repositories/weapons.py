from sqlalchemy import select, func
from sqlalchemy.dialects.postgresql import insert
from ..tables import WeaponConfiguration, Ruleset, RulesetLimit
from ....application.catalog import RulesetStatus
from ....domain.weapon_stats import INTEGERS

SERIES = 'weapon-stats'


class WeaponDefinitionsRepository:
    def __init__(self, session):
        self.session = session

    def register(self, definition):
        self.session.execute(insert(WeaponConfiguration).values(
            configuration_id=definition["Id"], configuration_json=definition
        ).on_conflict_do_nothing(index_elements=[WeaponConfiguration.configuration_id]))
        return self.session.get(WeaponConfiguration, definition["Id"]).configuration_json

    def definitions(self):
        return list(self.session.scalars(select(WeaponConfiguration.configuration_json)
                                         .order_by(WeaponConfiguration.configuration_id)))

    def tuning(self, *, lock=False):
        if lock:
            self.session.execute(select(func.pg_advisory_xact_lock(func.hashtextextended(SERIES, 0))))
        active = self.session.execute(select(Ruleset.id, Ruleset.version)
            .where(Ruleset.code == SERIES, Ruleset.status == RulesetStatus.PUBLISHED)
            .order_by(Ruleset.version.desc()).limit(1)).first()
        if not active:
            return 0, {}
        overrides = {}
        for row in self.session.scalars(select(RulesetLimit).where(RulesetLimit.ruleset_id == active.id)):
            convert = int if row.rule_key in INTEGERS else float
            overrides.setdefault(row.target_key, {})[row.rule_key] = convert(row.maximum)
        return active.version, overrides

    def publish_tuning(self, version, overrides):
        key = f'{SERIES}-v{version}'
        self.session.add(Ruleset(id=key, code=SERIES, version=version, status=RulesetStatus.PUBLISHED))
        self.session.flush()
        for identity, fields in overrides.items():
            for field, value in fields.items():
                self.session.add(RulesetLimit(ruleset_id=key, rule_key=field, target_key=identity,
                                              minimum=value, maximum=value))
