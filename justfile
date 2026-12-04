set minimum-version := '1.56.0'

[windows]
set shell := ['cmd.exe', '/d', '/c']

app_compose := 'docker compose -f compose.infra.yaml -f compose.app.yaml -f compose.proxy.docker.yaml'
debug_compose := 'docker compose -p wordoguessr-debug -f compose.infra.yaml'
debug_up := 'up -d --force-recreate --wait --wait-timeout 120'

[private]
default:
    @just --list

# Build the .NET solution and the UI.
build: build-backend build-ui

# Build and validate the UI, then run the backend tests.
check: build-ui test-backend

# Restore NuGet packages for the solution.
restore-backend:
    dotnet restore WordoGuessr.slnx

# Build the .NET solution.
build-backend:
    dotnet build WordoGuessr.slnx

alias test := test-backend

# Run the backend test suite. Integration tests require Docker.
test-backend:
    dotnet test WordoGuessr.slnx -m:1

# Install UI dependencies from the lockfile.
[working-directory('src/ui')]
install-ui:
    pnpm install --frozen-lockfile

# Lint, type-check, and build the UI.
[working-directory('src/ui')]
build-ui:
    pnpm build

# Run ESLint for the UI.
[working-directory('src/ui')]
lint-ui:
    pnpm lint

# Check TypeScript types for the UI.
[working-directory('src/ui')]
typecheck-ui:
    pnpm typecheck

# Start the Vite development server.
[working-directory('src/ui')]
dev-ui:
    pnpm dev

# Serve the production UI bundle locally.
[working-directory('src/ui')]
preview-ui:
    pnpm preview

# Build and start the full application stack.
[working-directory('deployment/docker')]
up:
    {{ app_compose }} up -d --build

# Stop the full stack and keep its volumes.
[working-directory('deployment/docker')]
down:
    {{ app_compose }} down

# Stop the full stack and remove its volumes.
[working-directory('deployment/docker')]
down-with-data:
    {{ app_compose }} down -v

build-webapi:
    dotnet build src/api/WordoGuessr.WebAPI/WordoGuessr.WebAPI.csproj

api-prepare-debug: build-webapi docker-debug-services-up

api-prepare-debug-host-mode: build-webapi docker-proxy-host-up

api-prepare-debug-migration-mode: build-webapi docker-migration-services-up

api-prepare-debug-cloudpub: build-webapi docker-proxy-cloudpub-up

[working-directory('deployment/docker')]
docker-debug-services-up:
    {{ debug_compose }} {{ debug_up }}

[working-directory('deployment/docker')]
docker-proxy-host-up:
    {{ debug_compose }} -f compose.proxy.host.yaml {{ debug_up }}

[working-directory('deployment/docker')]
docker-migration-services-up:
    {{ debug_compose }} {{ debug_up }} postgres otel-collector victoriametrics victorialogs grafana

[working-directory('deployment/docker')]
docker-proxy-cloudpub-up:
    {{ debug_compose }} -f compose.proxy.cloudpub.yaml {{ debug_up }}

[working-directory('deployment/docker')]
docker-debug-stack-down:
    {{ debug_compose }} -f compose.proxy.host.yaml down

# Stop the debug stack and remove its volumes and orphaned containers.
[working-directory('deployment/docker')]
docker-debug-stack-down-with-data:
    {{ debug_compose }} -f compose.proxy.host.yaml down --volumes --remove-orphans

[working-directory('deployment/docker')]
docker-debug-cloudpub-stack-down:
    {{ debug_compose }} -f compose.proxy.cloudpub.yaml down
