import argparse as ArgumentParsing
import hashlib as Hashing
import json as Json
from pathlib import Path
import re as RegularExpressions
import sys as System
import tarfile as Archives

System.path.insert(0, 'M:/Prototypes/KingBattle-Unity/Tools/Deployment')
import DeployServer


Root = Path(__file__).resolve().parents[1]


def RunRemote(Client, Source):
    Input, Output, Errors = Client.exec_command('python3 -', timeout=300)
    Input.write(Source)
    Input.channel.shutdown_write()
    Result = Output.read().decode('utf-8', errors='replace')
    Failure = Errors.read().decode('utf-8', errors='replace')
    if Result:
        print(Result, flush=True)
    if Failure:
        print(Failure, file=System.stderr, flush=True)
    if Output.channel.recv_exit_status() != 0:
        raise RuntimeError('Sacura release operation failed')


def Main():
    Parser = ArgumentParsing.ArgumentParser()
    Parser.add_argument('Action', choices=('stage', 'activate', 'check'))
    Parser.add_argument('--release', required=True)
    Parser.add_argument('--server-image', default='vatican-dedicated-server:20261223-protocol21-875b730')
    Parser.add_argument('--protocol', type=int, default=21)
    Options = Parser.parse_args()
    if RegularExpressions.fullmatch('[a-zA-Z0-9][a-zA-Z0-9-]{0,80}', Options.release) is None:
        raise ValueError('Invalid release name')
    Password = System.stdin.readline().rstrip('\r\n')
    RemoteDirectory = '/opt/vatican-defendor/updates/' + Options.release
    ArtifactDirectory = Root / 'Builds' / Options.release
    ArtifactDirectory.mkdir(parents=True, exist_ok=True)
    Client = DeployServer.Connect(Password, None)
    try:
        if Options.Action == 'stage':
            ArchivePath = ArtifactDirectory / 'Backend.tar.gz'
            with Archives.open(ArchivePath, 'w:gz') as Archive:
                Archive.add(Root / 'backend/game_backend/vatican_backend', arcname='vatican_backend',
                    filter=lambda Entry: None if '__pycache__' in Entry.name else Entry)
            Digest = Hashing.sha256(ArchivePath.read_bytes()).hexdigest()
            DeployServer.Execute(Client, 'mkdir -p -m 700 ' + RemoteDirectory)
            with Client.open_sftp() as Transfer:
                Transfer.put(str(ArchivePath), RemoteDirectory + '/Backend.tar.gz')
                Transfer.put(str(Root / 'backend/infra/Caddyfile.sacura'), RemoteDirectory + '/Caddyfile.vatican')
            RunRemote(Client, RemotePrelude(RemoteDirectory) + '\n' + f'''
import hashlib, tarfile
assert hashlib.sha256((Directory/'Backend.tar.gz').read_bytes()).hexdigest() == {Digest!r}
Before = Directory/'Before'
Before.mkdir(mode=0o700, exist_ok=True)
Backend = Inspect('vatican-prod-game_backend-1')
Dedicated = Inspect('vatican-dedicated-prod-unity_server-1')
Caddy = Inspect('sacura-staging-caddy-1')
Image = Json.loads(Run('docker', 'image', 'inspect', {Options.server_image!r}))[0]
Manifest = Json.loads(Run('docker', 'run', '--rm', '--entrypoint', 'cat', Image['Id'], '/opt/server/server-build.json'))
assert Manifest['protocolVersion'] == {Options.protocol}
State = {{'Backend': Backend, 'Dedicated': Dedicated, 'Caddy': Caddy,
    'ServerImage': {Options.server_image!r}, 'ServerImageId': Image['Id'], 'Protocol': Manifest['protocolVersion'],
    'BackendImage': 'vatican-game:{Options.release}'}}
StatePath = Before/'State.json'
StatePath.write_text(Json.dumps(State))
StatePath.chmod(0o600)
with (Before/'GameDatabase.dump').open('wb') as Backup:
    Processes.run(['docker', 'exec', 'vatican-prod-postgres-1', 'pg_dump', '-U', 'game', '-d', 'vatican_game', '-Fc'],
        stdout=Backup, check=True)
(Before/'GameDatabase.dump').chmod(0o600)
CaddyPath = Path(next(Mount['Source'] for Mount in Caddy['Mounts'] if Mount['Destination'] == '/etc/caddy/Caddyfile'))
(Before/'Caddyfile').write_text(CaddyPath.read_text())
with tarfile.open(Directory/'Backend.tar.gz') as Archive:
    Archive.extractall(Directory, filter='data')
BaseImage = 'vatican-game:{Options.release}-before'
Processes.run(['docker', 'tag', Backend['Image'], BaseImage], check=True)
(Directory/'Dockerfile.backend').write_text('FROM '+BaseImage+'\\nCOPY vatican_backend/ /app/vatican_backend/\\n')
Processes.run(['docker', 'build', '-f', str(Directory/'Dockerfile.backend'), '-t', State['BackendImage'], str(Directory)], check=True)
print(Json.dumps({{'Status': 'staged', 'Protocol': State['Protocol'], 'ServerImage': State['ServerImage']}}))
''')
        elif Options.Action == 'activate':
            RunRemote(Client, RemotePrelude(RemoteDirectory) + '\n' + '''
State = Json.loads((Directory/'Before/State.json').read_text())
Backend = Inspect('vatican-prod-game_backend-1')
Dedicated = Inspect('vatican-dedicated-prod-unity_server-1')
assert Backend['Image'] == State['Backend']['Image'], 'Backend changed after staging'
assert Dedicated['Image'] == State['Dedicated']['Image'], 'Dedicated server changed after staging'
PoolState = Run('docker', 'exec', 'vatican-prod-postgres-1', 'psql', '-U', 'game', '-d', 'vatican_game', '-At', '-c',
    "SELECT status || '|' || coalesce(current_run_id::text,'') FROM game_servers ORDER BY id")
if PoolState != 'ready|':
    print(Json.dumps({'Status': 'busy', 'Pool': PoolState}))
    raise SystemExit(4)
Environment = dict(Value.split('=', 1) for Value in Backend['Config']['Env'])
Pool = Json.loads(Environment['VD_SERVER_POOL_JSON'])
assert len(Pool) == 1
Pool[0].pop('webSocketUrl', None)
BackendOverride = Directory/'backend-image.yaml'
BackendOverride.write_text('services:\\n'+''.join('  '+Service+':\\n    image: '+State['BackendImage']+
    '\\n    environment:\\n      VD_SERVER_POOL_JSON: '+Json.dumps(Json.dumps(Pool))+'\\n'
    for Service in ('game_backend', 'game_rewards', 'game_rating_results')))
BackendOverride.chmod(0o600)
DedicatedOverride = Directory/'dedicated-image.yaml'
DedicatedOverride.write_text('services:\\n  unity_server:\\n    image: '+State['ServerImage']+
    '\\n    environment:\\n      VD_WEBSOCKET_ENABLED: "0"\\n')
BackendCommand = Compose(Backend, '/etc/vatican-defendor/backend.env')
DedicatedCommand = Compose(Dedicated, '/etc/vatican-defendor/dedicated.env')
Caddy = Inspect('sacura-staging-caddy-1')
CaddyPath = Path(next(Mount['Source'] for Mount in Caddy['Mounts'] if Mount['Destination'] == '/etc/caddy/Caddyfile'))
CaddyBefore = CaddyPath.read_text()
Start = '    # Vatican Defendor start'
End = '    # Vatican Defendor end'
assert CaddyBefore.count(Start) == 1 and CaddyBefore.count(End) == 1
Fragment = (Directory/'Caddyfile.vatican').read_text()
UpdatedCaddy = CaddyBefore.split(Start)[0]+Start+'\\n'+''.join('    '+Line+'\\n' for Line in Fragment.splitlines())+End+CaddyBefore.split(End)[1]
Reserved = Run('docker', 'exec', 'vatican-prod-postgres-1', 'psql', '-U', 'game', '-d', 'vatican_game', '-At', '-c',
    "UPDATE game_servers SET status='unavailable' WHERE id='"+Pool[0]['serverId']+
    "' AND status='ready' AND current_run_id IS NULL RETURNING id")
if Reserved.splitlines()[0:1] != [Pool[0]['serverId']]:
    print(Json.dumps({'Status': 'busy', 'Pool': Reserved}))
    raise SystemExit(4)
try:
    Processes.run(BackendCommand+['-f', str(BackendOverride), 'up', '-d', '--no-build', '--no-deps', '--wait',
        'game_backend', 'game_rewards', 'game_rating_results'], check=True)
    Processes.run(DedicatedCommand+['-f', str(DedicatedOverride), 'up', '-d', '--no-build', '--no-deps', 'unity_server'], check=True)
    CaddyPath.write_text(UpdatedCaddy)
    Processes.run(['docker', 'exec', 'sacura-staging-caddy-1', 'caddy', 'validate', '--config', '/etc/caddy/Caddyfile'], check=True)
    Processes.run(['docker', 'exec', 'sacura-staging-caddy-1', 'caddy', 'reload', '--config', '/etc/caddy/Caddyfile'], check=True)
except Exception:
    CaddyPath.write_text(CaddyBefore)
    Processes.run(DedicatedCommand+['up', '-d', '--no-build', '--no-deps', 'unity_server'], check=True)
    Processes.run(BackendCommand+['up', '-d', '--no-build', '--no-deps', '--wait',
        'game_backend', 'game_rewards', 'game_rating_results'], check=True)
    Processes.run(['docker', 'exec', 'sacura-staging-caddy-1', 'caddy', 'reload', '--config', '/etc/caddy/Caddyfile'], check=True)
    raise
print(Json.dumps({'Status': 'activated', 'Protocol': State['Protocol'], 'BrowserEnabled': False}))
''')
        else:
            RunRemote(Client, RemotePrelude(RemoteDirectory) + '\n' + '''
print(Run('docker', 'exec', 'vatican-prod-postgres-1', 'psql', '-U', 'game', '-d', 'vatican_game', '-c',
    'SELECT id,protocol_version,status,current_run_id,last_seen FROM game_servers'))
print(Run('docker', 'exec', 'vatican-dedicated-prod-unity_server-1', 'cat', '/opt/server/server-build.json'))
print(Run('curl', '--fail', '--silent', '--show-error', 'https://sacura-test.duckdns.org/health/ready'))
''')
    finally:
        Client.close()


def RemotePrelude(RemoteDirectory):
    return '''
import json as Json
from pathlib import Path
import subprocess as Processes
def Run(*Arguments):
    return Processes.check_output(Arguments, text=True).strip()
def Inspect(Name):
    return Json.loads(Run('docker', 'inspect', Name))[0]
def Compose(Container, EnvironmentPath):
    Labels = Container['Config']['Labels']
    Arguments = ['docker', 'compose', '--env-file', EnvironmentPath, '-p', Labels['com.docker.compose.project']]
    for File in Labels['com.docker.compose.project.config_files'].split(','):
        Arguments.extend(['-f', File])
    return Arguments
Directory = Path(''' + repr(RemoteDirectory) + ')\n'


if __name__ == '__main__':
    Main()
