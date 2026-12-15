from uuid import UUID, uuid4

from vatican_backend.application.commands import Assignment, RunResult, ServerRegistration
from vatican_backend.persistence.postgres.tables import OutboxMessage, Profile, WeaponConfiguration
from sqlalchemy import select

from .test_progression_lifecycle import RELEASE, xp_game


def test_circle_seed_survives_defeat_and_progress_advances_once(xp_game):
    client, slot, account, _ = xp_game
    use_case = client.app.state.use_cases.runs
    with client.app.state.database.transaction() as session:
        if session.get(WeaponConfiguration, 'spear.common') is None:
            session.add(WeaponConfiguration(configuration_id='spear.common', configuration_json={}))

    def start():
        use_case.register_server(slot.server_id, slot.secret, ServerRegistration(RELEASE, 12, 'udp-loopback'))
        pending = use_case.assign(account, respond_async=True, request_key=uuid4())
        assignment = use_case.server_assignment(slot.server_id, slot.secret)
        run_id = UUID(pending['runId'])
        use_case.acknowledge(slot.server_id, slot.secret, Assignment(run_id, assignment['generation']))
        player = use_case.assignment_status(run_id, account)
        assert player['campaignSeed'] == assignment['campaignSeed']
        assert player['campaignStage'] == assignment['campaignStage']
        return assignment, run_id

    def finish(assignment, run_id, outcome, church_level):
        return use_case.apply_result(slot.server_id, slot.secret,
            RunResult(run_id, assignment['generation'], account, RELEASE, outcome, church_level))

    first, first_run = start()
    assert first['campaignStage'] == 1
    assert finish(first, first_run, 'defeat', 4)['permanentReward'] == 0
    retry, retry_run = start()
    assert retry_run != first_run
    assert retry['campaignStage'] == 1 and retry['campaignSeed'] == first['campaignSeed']
    assert not finish(retry, retry_run, 'victory', 5)['replayed']
    assert finish(retry, retry_run, 'victory', 5)['replayed']
    with client.app.state.database.transaction() as session:
        assert session.get(Profile, account).campaign_stage == 2
        reward = session.scalar(select(OutboxMessage).where(
            OutboxMessage.aggregate_id == retry_run, OutboxMessage.destination == 'inventory'))
        assert reward.payload['configurationId'] == 'spear.common'
    second, second_run = start()
    assert second['campaignStage'] == 2 and second['campaignSeed'] != first['campaignSeed']
    finish(second, second_run, 'defeat', 1)

    with client.app.state.database.transaction() as session:
        session.get(Profile, account).campaign_stage = 100
    final, final_run = start()
    assert final['campaignStage'] == 100
    finish(final, final_run, 'victory', 5)
    next_cycle, _ = start()
    assert next_cycle['campaignStage'] == 101 and next_cycle['campaignSeed'] != final['campaignSeed']
