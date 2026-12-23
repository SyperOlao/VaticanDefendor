from sqlalchemy import func, select
from ..tables import Profile, Run, StarterTest


class ExperimentsRepository:
    def __init__(self, session):
        self.session = session

    def players(self, after=None):
        query = select(Profile.account_id, Profile.display_name, Profile.campaign_stage)
        if after is not None:
            query = query.where(Profile.account_id > after)
        return [{'id': str(key), 'name': name, 'stage': stage}
                for key, name, stage in self.session.execute(query.order_by(Profile.account_id).limit(250))]

    def known(self, ids):
        return set(self.session.scalars(select(Profile.account_id).where(Profile.account_id.in_(ids))))

    def current(self, lock=False):
        if lock:
            # Serialize publications, including two new tests competing for the same player.
            self.session.execute(select(func.pg_advisory_xact_lock(func.hashtextextended('starter_tests', 0))))
        return list(self.session.scalars(select(StarterTest).where(StarterTest.current)
                                        .order_by(StarterTest.created_at.desc())))

    def publish(self, previous, **values):
        if previous is not None:
            previous.current = False
            self.session.flush()
        self.session.add(StarterTest(current=True, **values))
        self.session.flush()

    def kit(self, account_id):
        row = self.session.scalars(select(StarterTest).where(
            StarterTest.current, StarterTest.status == 'active',
            StarterTest.members.has_key(str(account_id)))).one_or_none()
        if row is None:
            return None
        index = row.members[str(account_id)]
        return dict(test=str(row.id), version=row.version, group=index, **row.groups[index])

    def results(self):
        # One first server-acknowledged run per account and version, even if it has no result.
        test = Run.starter_snapshot['test'].astext
        version = Run.starter_snapshot['version'].as_integer()
        group = Run.starter_snapshot['group'].as_integer()
        first = (select(test.label('test'), version.label('version'), group.label('arm'),
                        Run.account_id, Run.outcome)
                 .where(Run.starter_snapshot.is_not(None), Run.started_at.is_not(None))
                 .distinct(test, version, Run.account_id)
                 .order_by(test, version, Run.account_id, Run.created_at, Run.id).subquery())
        c = first.c
        query = (select(c.test, c.version, c.arm, func.count(), func.count(c.outcome),
                        func.count().filter(c.outcome == 'victory'))
                 .group_by(c.test, c.version, c.arm).order_by(c.version.desc(), c.arm))
        return [dict(test=test_id, version=v, group=i, starts=n, completed=done, wins=wins)
                for test_id, v, i, n, done, wins in self.session.execute(query)]

    def history(self):
        return self.session.execute(select(StarterTest.id, StarterTest.version, StarterTest.groups)
                                    .where(StarterTest.status == 'active')).all()
