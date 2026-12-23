"""First approved attempt per assigned account. Automated probes stay separate."""
from pathlib import Path
import json
import os

from catalog import Board, Chart, Dataset
from presentation import identity
from serving import identifier

# Restrict the comparison styling to this dashboard, including user-selected dark themes.
STARTER_CSS = """
.dashboard-component-chart-holder:has(> h3 + p + p) {
  border-top: 3px solid #188c82;
}
.dashboard-component-chart-holder > h3 {
  font-weight: 600;
  margin-top: 0;
}
.dashboard-component-chart-holder > h3 + p:has(> strong:nth-of-type(2):last-child) strong {
  display: inline-block;
  padding: 3px 12px;
  font-size: 17px;
  border-radius: 4px;
  color: #15509b;
  background: #e5f0ff;
}
.dashboard-component-chart-holder > h3 + p:has(> strong:nth-of-type(2):last-child) strong + strong {
  color: #086c57;
  background: #d7f6ea;
}
.dashboard-component-chart-holder:has(.big_number_total) {
  border-left: 4px solid #2966ad;
}
.dashboard-component-chart-holder .big_number_total .subheader-line { font-size: 12px !important; }
.dashboard-component-chart-holder table tbody td:first-child { font-weight: 600; }
.dashboard-component-chart-holder table th { background-color: rgba(96,147,178,.12); }
"""


METRICS = {
    'assigned': ('count()', 'Назначено'),
    'joined': ('sum(exposed)', 'Вошли'),
    'settled': ('sum(finished)', 'Завершили'),
    'wins': ('sum(won)', 'Победы'),
    'win_rate': ('sum(won) / nullIf(sum(finished), 0)', 'Доля побед'),
    'exceptions': ('sum(mismatch)', 'Отклонения'),
    'avg_time': ('avgOrNull(elapsed_sec)', 'Время, с'),
    'avg_kills': ('avgOrNull(kills)', 'Убийства героем'),
    'avg_upgrades': ('avgOrNull(upgrades)', 'Улучшения'),
    'avg_church': ('avgOrNull(church)', 'Ур. церкви'),
    'avg_xp': ('avgOrNull(xp)', 'Опыт'),
    'wood_given': ('max(wood)', 'Дерево'),
    'attempts': ('sum(starts)', 'Входы в забеги'),
}
LABELS = {'kit': 'Группа / Дерево / Оружие', 'test_login': 'Тестовый логин', 'result': 'Первый забег',
          'received': 'Фактический старт', 'factor': 'Изменение', 'arm': 'Группа'}


def comparison_metrics():
    # Newcombe's interval for the difference between independent proportions.
    metrics = {}
    bounds = []
    for group, value in [('A', 0), ('B', 1)]:
        n = f'countIf(treatment={value} AND finished=1)'
        size = f'nullIf(toFloat64({n}),0)'
        p = f'(sumIf(won,treatment={value})/{size})'
        center = f'(({p}*{size}+1.9208)/({size}+3.8416))'
        half = f'(1.96*sqrt({size}*{p}*(1-{p})+0.9604)/({size}+3.8416))'
        bounds.append((p, f'({center}-{half})', f'({center}+{half})'))
        metrics['count_' + group] = (n, 'Итоги ' + group)
        metrics['win_' + group + '_rate'] = (p, 'Победы ' + group)
    (a, al, au), (b, bl, bu) = bounds
    delta = f'({b}-{a})'
    lower = f'{delta}-sqrt(pow({b}-{bl},2)+pow({au}-{a},2))'
    upper = f'{delta}+sqrt(pow({bu}-{b},2)+pow({a}-{al},2))'
    metrics['avg_diff'] = (f'100*{delta}', 'B − A, п.п.')
    metrics['avg_lower'] = (f'100*({lower})', '95% от')
    metrics['avg_upper'] = (f'100*({upper})', '95% до')
    return metrics


RESULTS = Dataset('starter_results', 'Первый вход и его результат', '', METRICS, 'enrolled_at')
FACTORS = Dataset('starter_factors', 'Сравнение двух вариантов по каждому фактору', '',
                  comparison_metrics(), 'enrolled_at')


def board():
    def chart(name, title, metrics, dimensions=('kit',), *, kind='table', pilot=0, height=34, **kwargs):
        return Chart('starter-' + name, title, RESULTS.name, kind, metrics, dimensions,
                     where_filters=(('pilot', 'IN', (pilot,)),), height=height, **kwargs)

    def number(name, title, caption, description):
        return chart(name, title, (name,), (), kind='big_number_total', height=19,
                     subheader=caption, description=description)

    return Board('vatican-starter', 'A/B-тест старта',
        '**С каким набором чаще побеждают в первом забеге?** Учитываем только известные исходы. '
        'Период — по дате назначения группы (UTC).', (
        (number('assigned', 'Тестовые игроки', 'Без автопроверок',
                'Сколько аккаунтов распределили по группам за выбранный период. Сюда входят и те, кто ещё не начал играть.'),
         number('joined', 'Вошли в матч', 'Допуск сервера',
                'Сколько участников сервер допустил хотя бы в один забег. Повторные входы одного игрока не увеличивают число участников.'),
         number('settled', 'Есть результат', 'Первая попытка',
                'Участники с известным исходом первого забега. На это число делим количество побед. Если оно равно нулю, доля побед пока неизвестна.'),
         number('exceptions', 'Другой старт', 'Расхождение с группой',
                'В первом забеге игрок получил другой запас дерева или другое оружие. Проверьте выдачу по аккаунтам ниже. Игрок остаётся в назначенной группе.')),
        (chart('funnel', 'От назначения до первой победы', ('assigned','joined','settled','wins','win_rate','exceptions'),
               description='Сравните число вошедших и завершивших в каждой группе. Победы считаются только по первой попытке. Если её итог неизвестен, более поздняя победа его не заменяет.',
               order_by=(('kit', True),)),),
        (Chart('starter-effect', 'Изменение доли побед в процентных пунктах', FACTORS.name, 'table',
               tuple(FACTORS.metrics), ('factor',), height=28,
               description='Если B − A больше нуля, у варианта B выше доля побед. Последние два столбца показывают границы 95% доверительного интервала. Для сравнения нужен хотя бы один результат в каждой группе.',
               guide='Для дерева объединены оба вида оружия, для оружия — оба запаса дерева. '
                     'Учитывается итог первого входа каждого игрока. Если группа пустая, разница не рассчитана. '
                     'При неполной выборке или интервале, включающем ноль, вывод о преимуществе делать рано.',
               guide_height=13),),
        (chart('play', 'Первый матч по каждому набору. Средние по полученным итогам',
               ('settled','avg_time','avg_kills','avg_upgrades','avg_church','avg_xp'),
               description='Сначала сравните число завершивших. Средние рассчитаны по известным значениям. Время от входа до завершения включает паузы и переподключения.',
               order_by=(('kit', True),)),),
        (chart('players', 'Проверка выдачи по аккаунтам', ('attempts',), ('test_login','kit','received','result'),
               description='Сверьте назначенный набор с фактическим стартом в первом забеге. Столбец входов показывает число разных забегов аккаунта.',
               height=50, order_by=(('test_login', True),)),),
        (chart('stock', 'Дерево по назначению', ('wood_given',), ('arm',), kind='echarts_timeseries_bar',
               description='Назначенный запас дерева для контрольных запусков. Фактическую выдачу проверьте в таблице ниже.',
               pilot=1, height=32),
         chart('bots', 'От входа до конца матча, с', ('avg_time',), ('arm',),
               description='Среднее время первого контрольного забега по группам в секундах. Учитываются только забеги с известным итогом. Эти аккаунты исключены из сравнения игроков.',
               kind='echarts_timeseries_bar', pilot=1, height=32, format=',.1f')),
        (chart('pilot', 'Контрольные запуски Unity', ('avg_time','avg_kills','avg_upgrades','avg_xp'),
               ('kit','received','result'), pilot=1, order_by=(('kit', True),),
               description='Автопроверки показывают, какой набор выдал сервер и дошёл ли результат до аналитики. По этим запускам нельзя оценивать баланс для игроков.'),),
    ), show_limit_note=False, intro_sections=(
        ('01　Стартовое дерево', '**A　150**　→　**B　300**\n\n'
         'Вариант B добавляет 150 дерева. Камень и железо в обеих группах стартуют с нуля.'),
        ('02　Стартовое оружие', '**A　Меч**　→　**B　Копьё**\n\n'
         'Базовый урон 30 → 20, дальность 2,34 → 3,90 м. Интервал 0,25 с у обоих. Каталог от 23.12.2026.'),
        ('Как читать группы', '**AA** — обычный старт. **BA** — больше дерева. **AB** — копьё. **BB** — оба изменения.\n\n'
         'Первая буква обозначает дерево, вторая — оружие.'),
    ),
        row_headers=((5, 'Автопроверка сервера. Эти аккаунты исключены из сравнения выше'),),
        footer='Время считается от допуска сервера до итога, включая паузы. Один аккаунт даёт один результат. Повторный вход в тот же матч не меняет счётчики. '
               'Входы обновляются каждую минуту, итоги — каждые пять минут. Кэш графиков до минуты. '
               'Для оценки разницы используется 95% интервал Ньюкомба. Это пилотная выборка.',
        footer_height=15)


def provision_starter(admin, target, reader, app):
    from bootstrap import provision_superset, dashboard_url
    from player_catalog import board as player_board
    from production_presentation import boards, DESCRIPTION_CSS
    from superset import db
    from superset.models.dashboard import Dashboard
    from superset.connectors.sqla.models import SqlaTable
    sql = Path(__file__).with_name('sql').joinpath('06_starter.sql').read_text()
    for stmt in sql.format(bi=identifier(target)).split(';'):
        if stmt.strip():
            admin.command(stmt.strip())
    spec = board()
    other = boards() + [player_board(False, None)]
    provision_superset(target, reader, boards=[spec], navigation_boards=[spec, *other],
        dataset_specs=[RESULTS, FACTORS], column_labels={d.name: LABELS for d in (RESULTS, FACTORS)},
        plain_legends=True,
        dashboard_css=DESCRIPTION_CSS.replace('/* VD_GUIDANCE_END */', STARTER_CSS + '/* VD_GUIDANCE_END */'),
        period='No filter', superset_app=app)
    with app.app_context():
        # Keep test traffic in raw facts and player diagnostics, outside business KPIs.
        for name in ('runs', 'xp', 'level_ups', 'level_gifts', 'case_openings', 'shop_purchases'):
            dataset = db.session.query(SqlaTable).filter_by(uuid=identity('dataset', name)).one_or_none()
            if dataset:
                bi = identifier(target)
                dataset.sql = (f'SELECT * FROM {bi}.{identifier(name + "_snapshot")} '
                               f'WHERE player_id NOT IN (SELECT player_id FROM {bi}.starter_roster)')
        link = f'**[A/B-тест старта]({dashboard_url(app, spec.slug)})**'
        for page in other:
            obj = db.session.query(Dashboard).filter_by(uuid=identity('dashboard', page.slug)).one_or_none()
            if obj is None:
                continue
            positions = json.loads(obj.position_json)
            intro = positions.get('MARKDOWN-INTRO', {}).get('meta', {})
            if intro.get('code') and link not in intro['code']:
                intro['code'] = link + '　' + intro['code']
                obj.position_json = json.dumps(positions, ensure_ascii=False)
        db.session.commit()


if __name__ == '__main__':
    from superset.app import create_app
    from verify import client
    admin = client()
    try:
        provision_starter(admin, os.getenv('VD_SUPERSET_BI_DATABASE', 'vatican_bi'),
                          os.getenv('VD_SUPERSET_CLICKHOUSE_USER', 'vatican_superset'), create_app())
    finally:
        admin.close()
