"""Versioned, administrator-managed loadouts. Old matches keep their original snapshot."""
from alembic import op
import sqlalchemy as sa
from sqlalchemy.dialects.postgresql import JSONB

revision = '0005_starter_tests'
down_revision = '0004_infernal_circles'
branch_labels = None
depends_on = None


def upgrade():
    op.create_table('starter_tests',
        sa.Column('id', sa.Uuid(), primary_key=True),
        sa.Column('version', sa.Integer(), primary_key=True),
        sa.Column('name', sa.String(80), nullable=False),
        sa.Column('status', sa.String(12), nullable=False),
        sa.Column('groups', JSONB(), nullable=False),
        sa.Column('members', JSONB(), nullable=False),
        sa.Column('actor', sa.Uuid(), nullable=False),
        sa.Column('current', sa.Boolean(), nullable=False),
        sa.Column('created_at', sa.DateTime(timezone=True), nullable=False, server_default=sa.func.now()),
        sa.CheckConstraint("status IN ('draft','active','paused','finished')", name='status'))
    op.create_index('starter_current', 'starter_tests', ['id'], unique=True, postgresql_where=sa.text('current'))
    op.add_column('runs', sa.Column('starter_snapshot', JSONB(), nullable=True))
    op.create_index('starter_results', 'runs', ['account_id', 'created_at'],
                    postgresql_where=sa.text('starter_snapshot IS NOT NULL'))


def downgrade():
    op.drop_index('starter_results', table_name='runs')
    op.drop_column('runs', 'starter_snapshot')
    op.drop_table('starter_tests')
