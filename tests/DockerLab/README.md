# Corvus Docker integration tests

Use a disposable Linux VM or a private network and mount namespace with only loopback. Run the tests as an unprivileged user. Keep production credentials, real data, the default Docker socket, and host service sockets outside the lab. The deployment tests deliberately move an image tag and induce a database failure. Run the suites sequentially.

## Fixtures

- Prepare two dedicated Docker engines with separate data directories, execution directories, containerd processes, PID files and Unix sockets. Disable the default bridge, port publishing and forwarding. The test containers use network mode `none`.
- Start a private registry on `127.0.0.1:5000` inside the lab. Import two different Linux BusyBox images as `localhost:5000/lab/app:old` and `localhost:5000/lab/app:latest`. Push both tags to this registry from engine A. Load the latest image into engine B as well. Both images need a writable /tmp and the commands in seed.sh.
- The lab owner supplies the exact sockets and expected data roots. Keep the default Docker socket hidden. Each test validates its target before writing. Do not reuse the engines for another job.
- Install .NET 10 and Docker Compose v2. Restore and build the projects before disconnecting the network. The examples below assume that the environment variables point to the isolated engines. The script seed.sh expects a statically linked BusyBox at /usr/bin/busybox and a running local registry.

```bash
set -eu
unset DOCKER_HOST DOCKER_SOCKET DOCKER_CONTEXT CORVUS_DATA_DIR
export CORVUS_LAB_SOCKET="$LAB_DIR/docker.sock" CORVUS_LAB_ROOT="$LAB_DIR/data"
export CORVUS_LAB_SOCKET_B="$LAB_DIR/docker-b.sock" CORVUS_LAB_ROOT_B="$LAB_DIR/data-b"
bash tests/DockerLab/seed.sh
dotnet test tests/Corvus.Api.Tests -c Release --no-build --no-restore
export DOCKER_SOCKET="$CORVUS_LAB_SOCKET" DOCKER_SOCKET_B="$CORVUS_LAB_SOCKET_B"
export HUB_DLL="$PWD/src/Corvus.Api/bin/Release/net10.0/Corvus.Api.dll"
export AGENT_DLL="$PWD/src/Corvus.Agent/bin/Release/net10.0/Corvus.Agent.dll"
python3 -B tests/DockerLab/tunnel.py
```

For Native AOT, export HUB_BIN and AGENT_BIN pointing to the native executables and run the same Python command with CORVUS_LAB_NATIVE=1. The tunnel probe starts two agents and a Hub, disconnects one agent and restarts the test Hub. It checks the actual Docker container IDs, telemetry fields and matching activity across reconnection. Synthetic data and credentials stay in a temporary directory.

Without CORVUS_LAB_SOCKET, the Docker integration cases are skipped. Destroy the isolated engines, registry and data directories after testing. A failed lab process may leave fixtures in those engines.
