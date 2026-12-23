"""Editable combat values for existing Unity weapon configurations."""
from decimal import Decimal

POSITIVE = {
    'Damage', 'AttackInterval', 'Range', 'HalfWidth', 'TipWidthScale', 'DashDamageMultiplier',
    'DashDistance', 'DashRange', 'DashDuration', 'SpecialCooldown',
}
NONNEGATIVE = {
    'DamagePerLevel', 'SpeedPerLevel', 'SpecialDamageMultiplier', 'SpecialRadius', 'SpecialDistance',
    'SpecialDuration', 'FinishDamageMultiplier', 'FinishRadius', 'SpecialPush', 'LaunchHeight',
    'JumpHeight', 'DefenseRadius', 'DefensePush', 'DefenseDuration', 'DefenseShield', 'DefenseHealing',
    'DefenseStamina', 'DefenseDamageBonus', 'DefenseDamageDuration', 'DefensePulse',
}
INTEGERS = {'MaximumLevel', 'ExperiencePerLevel', 'ExperiencePerRun', 'SpecialAbility', 'DefenseAbility'}
FIELDS = POSITIVE | NONNEGATIVE | INTEGERS


def validate_changes(current, changes):
    if not changes or changes.keys() - FIELDS:
        raise ValueError('Unknown weapon field')
    for name, value in changes.items():
        if type(value) not in (int, float) or not 0 <= value <= 1_000_000:
            raise ValueError('Invalid weapon value')
        if name in INTEGERS and type(value) is not int:
            raise ValueError('Expected integer')
        if name in POSITIVE | {'ExperiencePerLevel', 'MaximumLevel'} and value <= 0:
            raise ValueError('Expected positive value')
        # PostgreSQL ruleset limits preserve six decimal places. Never silently round an edit.
        if Decimal(str(value)).normalize().as_tuple().exponent < -6:
            raise ValueError('Invalid weapon precision')
    result = {**current, **changes}
    if result['SpecialAbility'] not in (0, 1, 2, 3) or result['DefenseAbility'] not in (0, 4, 5):
        raise ValueError('Invalid weapon ability')
    if result['SpecialAbility'] and result['SpecialDuration'] <= 0:
        raise ValueError('Invalid special duration')
    if result['DefenseAbility'] and min(result['DefenseRadius'], result['DefenseDuration']) <= 0:
        raise ValueError('Invalid defense duration or radius')
    return result


def combat_snapshot(snapshot):
    """Unity rejects over-cap weapons. Preserve earned levels without changing pinned XP rules."""
    if not snapshot:
        return snapshot
    levels = {}
    for item in snapshot['Weapons']:
        key = item['ConfigurationId']
        levels[key] = max(levels.get(key, 0), item['Level'])
    return {**snapshot, 'Configurations': [
        {**row, 'MaximumLevel': levels[row['Id']]}
        if levels.get(row['Id'], 0) > row.get('MaximumLevel', 0) else row
        for row in snapshot['Configurations']
    ]}
