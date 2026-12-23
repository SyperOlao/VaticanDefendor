"""A test changes only the dedicated combat loadout, never ownership or reward delivery."""
from uuid import UUID, uuid4, uuid5

from .errors import ApplicationError
from ..domain.weapon_stats import combat_snapshot


def combat_kit(run):
    kit = run.starter_snapshot
    if not kit:
        return combat_snapshot(run.weapon_snapshot)
    instance = str(uuid5(run.id, 'starter-test'))
    return {**run.weapon_snapshot,
            'Weapons': [dict(InstanceId=instance, ConfigurationId=kit['weapon'], Level=1, Experience=0)],
            'Loadout': [instance], 'StarterTestId': kit['test'], 'StarterGroup': chr(65 + kit['group']),
            'StarterWood': kit['wood'], 'StarterStone': kit['stone'], 'StarterIron': kit['iron']}


def dashboard(repo):
    results = repo.results()
    history = {(str(key), version): groups for key, version, groups in repo.history()}
    stats = {}
    for result in results:
        definition = history[(result['test'], result['version'])][result['group']]
        stats.setdefault(result['test'], []).append({**result, 'kit': definition})
    return [dict(id=str(row.id), name=row.name, version=row.version, groups=row.groups,
                 members=row.members, status=row.status, results=stats.get(str(row.id), []))
            for row in repo.current()]


def publish(work, actor, data):
    tests = work.experiments.current(lock=True)
    previous = next((row for row in tests if row.id == data['id']), None)
    if ((data['id'] is not None and previous is None) or
            data['version'] != (previous.version if previous else 0)):
        raise ApplicationError(409, 'Experiment changed')
    if previous and previous.status == 'finished':
        raise ApplicationError(409, 'Experiment closed')
    if data['status'] in ('paused', 'finished') and (not previous or previous.status == 'draft'):
        raise ApplicationError(422, 'Invalid experiment state')
    if previous and previous.status != 'draft' and data['status'] == 'draft':
        raise ApplicationError(422, 'Invalid experiment state')
    groups = data['groups']
    if len({g['name'].casefold() for g in groups}) != len(groups):
        raise ApplicationError(422, 'Duplicate group name')
    if {g['weapon'] for g in groups} - {row['Id'] for row in work.weapons.definitions()}:
        raise ApplicationError(422, 'Unknown starter weapon')
    members = data['members']
    ids = {UUID(player) for player in members}
    if ids != work.experiments.known(ids):
        raise ApplicationError(422, 'Unknown player')
    if any(index >= len(groups) for index in members.values()):
        raise ApplicationError(422, 'Unknown group')
    if data['status'] == 'active':
        if len(set(members.values())) != len(groups):
            raise ApplicationError(422, 'Empty group')
        for other in tests:
            if other.id != data['id'] and other.status == 'active' and members.keys() & other.members.keys():
                raise ApplicationError(409, 'Player already assigned')
    key = data['id'] or uuid4()
    work.experiments.publish(previous, id=key, actor=actor, name=data['name'], status=data['status'],
                             version=data['version'] + 1, groups=groups, members=members)
    return dict(selected=str(key), tests=dashboard(work.experiments))
