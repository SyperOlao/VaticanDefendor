from .errors import ApplicationError
from .ports import UnitOfWorkFactory
from ..domain.weapon_media import media_name
from ..domain.weapon_stats import validate_changes


class WeaponDefinitionsUseCases:
    def __init__(self, uow: UnitOfWorkFactory, catalog: list[dict]):
        self.uow, self.catalog = uow, catalog

    def register_catalog(self):
        with self.uow() as work:
            for definition in self.catalog:
                if work.weapons.register(definition) != definition:
                    raise ValueError("Weapon configuration is immutable; use a new Id")

    def get(self):
        with self.uow() as work:
            _, overrides = work.weapons.tuning()
            return [{**row, **overrides.get(row['Id'], {})} for row in work.weapons.definitions()]

    @staticmethod
    def _base(repository):
        return {r['Id']: {'ExperiencePerRun': r['ExperiencePerLevel'], **r} for r in repository.definitions()}

    def editor(self):
        with self.uow() as work:
            version, overrides = work.weapons.tuning()
            return {'version': version, 'weapons': [
                {**row, **overrides.get(key, {})} for key, row in self._base(work.weapons).items()]}

    def update(self, expected, changes):
        with self.uow() as work:
            version, overrides = work.weapons.tuning(lock=True)
            if version != expected:
                raise ApplicationError(409, 'Weapon catalog changed')
            base = self._base(work.weapons)
            if not changes or changes.keys() - base.keys():
                raise ApplicationError(422, 'Invalid weapon configuration')
            current = {key: {**row, **overrides.get(key, {})} for key, row in base.items()}
            for key, fields in changes.items():
                try:
                    current[key] = validate_changes(current[key], fields)
                except ValueError:
                    raise ApplicationError(422, 'Invalid weapon parameters') from None
                # Save only overrides, preserving the original precision of every other field.
                overrides[key] = {k: v for k, v in current[key].items() if v != base[key][k]}
                if 'ExperiencePerLevel' in overrides[key]:
                    overrides[key]['ExperiencePerRun'] = current[key]['ExperiencePerRun']
            work.weapons.publish_tuning(version + 1, overrides)
            return {'version': version + 1, 'weapons': list(current.values())}

    def media_stem(self, configuration_id: str) -> str:
        for definition in self.get():
            if definition["Id"] == configuration_id:
                return media_name(definition)
        raise ApplicationError(404, "Weapon configuration not found")
