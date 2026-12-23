import argparse
import fcntl
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import time
import uuid


Root = Path("/opt/vatican-defendor/workers")
Database = ["docker", "exec", "vatican-prod-postgres-1", "psql", "-X", "-v", "ON_ERROR_STOP=1",
            "-U", "game", "-d", "vatican_game", "-Atq", "-c"]


def Read(*Arguments):
    return subprocess.check_output(Arguments, text=True).strip()


def Inspect(Name):
    return json.loads(Read("docker", "inspect", Name))[0]


def Compose(Container, Environment, Project=None):
    Labels = Container["Config"]["Labels"]
    Command = ["docker", "compose", "--env-file", "/etc/vatican-defendor/" + Environment + ".env",
               "-p", Project or Labels["com.docker.compose.project"]]
    for File in Labels["com.docker.compose.project.config_files"].split(","):
        Command.extend(["-f", File])
    return Command


def Status():
    print(Read(*Database, "SELECT port, status, protocol_version, now()-last_seen AS age "
               "FROM game_servers ORDER BY port"), flush=True)


def Scale(Count):
    Backend = Inspect("vatican-prod-game_backend-1")
    Dedicated = Inspect("vatican-dedicated-prod-unity_server-1")
    Environment = dict(Value.split("=", 1) for Value in Backend["Config"]["Env"])
    Pool = json.loads(Environment["VD_SERVER_POOL_JSON"])
    First = Pool[0]
    BasePort = int(First["port"])
    if Count < 1 or BasePort + Count > 65536:
        raise ValueError("Count must fit the available UDP port range and include the primary worker.")
    for Index, Slot in enumerate(Pool):
        if int(Slot["port"]) != BasePort + Index or Slot["host"] != First["host"] or Slot["transport"] != "dtls":
            raise RuntimeError("Unexpected pool layout. No changes applied.")
    OriginalCount = len(Pool)
    for Index in range(OriginalCount, Count):
        Port = BasePort + Index
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as Probe:
            Probe.bind(("0.0.0.0", Port))
        Pool.append(dict(First, port=Port, serverId=str(uuid.uuid4()), secret=secrets.token_hex(32)))
    if Count > OriginalCount:
        Command = Compose(Backend, "backend")
        Override = Root / ("pool-" + str(Count) + "-" + str(time.time_ns()) + ".json")
        Services = ["game_backend", "game_rewards", "game_rating_results"]
        Definition = {"environment": {"VD_SERVER_POOL_JSON": json.dumps(Pool, separators=(",", ":")).replace("$", "$$")}}
        Override.write_text(json.dumps({"services": dict.fromkeys(Services, Definition)}))
        Updated = Command + ["-f", str(Override)]
        Configuration = json.loads(Read(*Updated, "config", "--format", "json"))
        Service = Configuration["services"]["game_backend"]
        if Service["image"] != Backend["Config"]["Image"] or json.loads(Service["environment"]["VD_SERVER_POOL_JSON"]) != Pool:
            raise RuntimeError("Backend configuration mismatch.")
        if Read(*Database, "SELECT count(*) FROM game_servers WHERE current_run_id IS NOT NULL") != "0":
            raise RuntimeError("An active run prevents backend replacement. Retry after it ends.")
        Up = ["up", "-d", "--no-build", "--no-deps", "--wait", *Services]
        try:
            subprocess.run(Updated + Up, check=True)
        except subprocess.CalledProcessError:
            subprocess.run(Command + Up, check=True)
            raise
    Running = set(Read("docker", "ps", "--format", "{{.Names}}").splitlines())
    for Index, Slot in enumerate(Pool[1:], 1):
        Port = str(Slot["port"])
        Project = "vatican-dedicated-" + Port
        Name = Project + "-unity_server-1"
        Identifier = str(uuid.UUID(Slot["serverId"]))
        if Index >= Count:
            if Name in Running:
                Parked = Read(*Database, "UPDATE game_servers SET status='unavailable' WHERE id='" + Identifier +
                              "' AND status='ready' AND current_run_id IS NULL RETURNING id")
                if Parked != Identifier:
                    raise RuntimeError("Worker on port " + Port + " is busy. It was left running.")
                subprocess.run(["docker", "stop", "-t", "30", Name], check=True)
            continue
        if Name in Running:
            continue
        Command = Compose(Dedicated, "dedicated", Project)
        Settings = dict(os.environ, VD_SERVER_ID=Identifier, VD_SERVER_PORT=Port, VD_SERVER_SECRET=Slot["secret"])
        subprocess.run(Command + ["up", "-d", "--no-build", "--no-deps", "unity_server"], env=Settings, check=True)
    Expected = ",".join("'" + str(uuid.UUID(Slot["serverId"])) + "'" for Slot in Pool[:Count])
    Deadline = time.monotonic() + 90
    while time.monotonic() < Deadline:
        Live = Read(*Database, "SELECT count(*) FROM game_servers WHERE id IN (" + Expected +
                    ") AND status IN ('ready','assigned','occupied') AND last_seen > now()-interval '15 seconds' "
                    "AND (protocol_version,content_release_id) = (SELECT protocol_version,content_release_id "
                    "FROM game_servers WHERE id='" + str(uuid.UUID(First["serverId"])) + "')")
        if int(Live) == Count:
            Status()
            return
        time.sleep(2)
    Status()
    raise RuntimeError("Worker registration timed out.")


if __name__ == "__main__":
    Parser = argparse.ArgumentParser()
    Parser.add_argument("Count", nargs="?", type=int, default=4)
    Parser.add_argument("--status", action="store_true")
    Options = Parser.parse_args()
    os.umask(0o077)
    Root.mkdir(mode=0o700, exist_ok=True)
    with (Root / "scale.lock").open("a") as Lock:
        fcntl.flock(Lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        if Options.status:
            Status()
        else:
            Scale(Options.Count)
