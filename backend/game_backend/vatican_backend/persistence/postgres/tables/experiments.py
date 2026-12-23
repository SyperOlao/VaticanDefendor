from uuid import UUID

from sqlalchemy import CheckConstraint, Index, String, text
from sqlalchemy.dialects.postgresql import JSONB
from sqlalchemy.orm import Mapped, mapped_column

from ..base import Base, CreatedAtMixin


class StarterTest(CreatedAtMixin, Base):
    __tablename__ = 'starter_tests'
    id: Mapped[UUID] = mapped_column(primary_key=True)
    version: Mapped[int] = mapped_column(primary_key=True)
    name: Mapped[str] = mapped_column(String(80))
    status: Mapped[str] = mapped_column(String(12))
    groups: Mapped[list] = mapped_column(JSONB)
    members: Mapped[dict] = mapped_column(JSONB)
    actor: Mapped[UUID]
    current: Mapped[bool]
    __table_args__ = (
        CheckConstraint("status IN ('draft','active','paused','finished')", name='status'),
        Index('starter_current', 'id', unique=True, postgresql_where=text('current')),
    )
