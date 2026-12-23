"""Small rolling window of Linux host counters visible to the game API."""
import asyncio
from collections import deque
from contextlib import asynccontextmanager, suppress
from pathlib import Path
import shutil
import time

INTERVAL = 5
WINDOW = 300


def cpu_times(proc):
    # guest and guest_nice are already counted in user and nice.
    with (proc / 'stat').open() as counters:
        name, *fields = counters.readline().split()
    if name != 'cpu' or len(fields) < 8:
        raise ValueError('Missing CPU counters')
    user, nice, system, idle, wait, irq, softirq, steal = map(int, fields[:8])
    busy = user + nice + system + irq + softirq
    return busy, busy + idle + wait + steal


def cpu_percent(previous, current):
    if previous is None or current is None:
        return None
    busy, total = current[0] - previous[0], current[1] - previous[1]
    if total <= 0 or not 0 <= busy <= total:
        return None
    return round(100 * busy / total, 1)


def memory_usage(proc):
    values = {}
    for line in (proc / 'meminfo').read_text().splitlines():
        if line.startswith(('MemTotal:', 'MemAvailable:')):
            key, value, unit = line.split()
            if unit == 'kB':
                values[key] = int(value) * 1024
    total, available = values['MemTotal:'], values['MemAvailable:']
    if total <= 0 or not 0 <= available <= total:
        raise ValueError('Invalid memory counters')
    return {'used': total - available, 'total': total}


def read_optional(read):
    try:
        return read()
    except (OSError, ValueError, IndexError, KeyError):
        return None


def sample(previous, proc=Path('/proc')):
    current = read_optional(lambda: cpu_times(proc))
    memory = read_optional(lambda: memory_usage(proc))
    disk = read_optional(lambda: shutil.disk_usage('/'))
    load = read_optional(lambda: list(map(float, (proc / 'loadavg').read_text().split()[:3])))
    uptime = read_optional(lambda: int(float((proc / 'uptime').read_text().split()[0])))
    point = {'at': int(time.time()), 'cpu': cpu_percent(previous, current),
             'memory': round(100 * memory['used'] / memory['total'], 1) if memory else None}
    return current, point, {'memory': memory, 'load': load, 'uptime': uptime,
                            'disk': {'used': disk.used, 'total': disk.total} if disk else None}


@asynccontextmanager
async def monitor_server(app):
    # Publish immutable snapshots. A dashboard request never sleeps or samples the host.
    history = deque(maxlen=WINDOW // INTERVAL + 1)

    async def collect():
        previous = None
        while True:
            previous, point, resources = await asyncio.to_thread(sample, previous)
            if history and point['at'] <= history[-1]['at']:
                history.clear()
            while history and history[0]['at'] < point['at'] - WINDOW:
                history.popleft()
            history.append(point)
            app.state.server_load = {**resources, 'history': list(history)}
            await asyncio.sleep(INTERVAL)

    app.state.server_load = None
    task = asyncio.create_task(collect())
    try:
        yield
    finally:
        task.cancel()
        with suppress(asyncio.CancelledError):
            await task
