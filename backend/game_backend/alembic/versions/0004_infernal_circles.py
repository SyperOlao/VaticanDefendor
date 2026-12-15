from alembic import op
import sqlalchemy as sa

revision = '0004_infernal_circles'
down_revision = '0003_prestige_resets'
branch_labels = None
depends_on = None


def upgrade():
    op.add_column('profiles', sa.Column('campaign_stage', sa.Integer(), nullable=False, server_default='1'))
    op.create_check_constraint(op.f('ck_profiles_campaign_stage'), 'profiles', 'campaign_stage >= 1')
    op.add_column('runs', sa.Column('campaign_stage', sa.Integer(), nullable=True))
    op.create_check_constraint(op.f('ck_runs_campaign_stage'), 'runs', 'campaign_stage >= 1')


def downgrade():
    op.drop_constraint(op.f('ck_runs_campaign_stage'), 'runs', type_='check')
    op.drop_column('runs', 'campaign_stage')
    op.drop_constraint(op.f('ck_profiles_campaign_stage'), 'profiles', type_='check')
    op.drop_column('profiles', 'campaign_stage')
