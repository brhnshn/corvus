# Stage 1: Build Frontend (React + Vite + Tailwind CSS)
FROM node:22-alpine AS web-build
WORKDIR /src/Corvus.Web
ARG APP_VERSION=1.0.0
ENV VITE_APP_VERSION=${APP_VERSION}
COPY src/Corvus.Web/package*.json ./
RUN npm ci
COPY src/Corvus.Web/ ./
RUN npm run build

# Stage 2: Build Backend (.NET 9 Native AOT)
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS api-build
# Install native compilation dependencies for Linux Native AOT
RUN apt-get update && apt-get install -y --no-install-recommends clang zlib1g-dev && rm -rf /var/lib/apt/lists/*

WORKDIR /src
COPY src/Corvus.Api/Corvus.Api.csproj ./Corvus.Api/
RUN dotnet restore ./Corvus.Api/Corvus.Api.csproj -r linux-x64

COPY src/Corvus.Api/ ./Corvus.Api/
# Copy the compiled frontend directly into wwwroot
COPY --from=web-build /src/Corvus.Api/wwwroot/ ./Corvus.Api/wwwroot/

WORKDIR /src/Corvus.Api
ARG APP_VERSION=1.0.0
RUN dotnet publish -c Release -r linux-x64 -o /app/publish -p:Version=${APP_VERSION}

# Stage 3: Minimal Distroless/Deps Runtime Container (<30MB RAM target)
FROM mcr.microsoft.com/dotnet/runtime-deps:9.0
# Pull Debian security fixes released after the base image was published (glibc, util-linux, pam, zlib, zstd ...)
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get upgrade -y --no-install-recommends \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data
WORKDIR /app
COPY --from=api-build /app/publish ./

ARG APP_VERSION=1.0.0
ENV CORVUS_PORT=8090 \
    CORVUS_DATA_DIR=/data \
    DOCKER_SOCKET=/var/run/docker.sock \
    CORVUS_VERSION=${APP_VERSION} \
    DOTNET_gcServer=0 \
    DOTNET_gcConcurrent=0 \
    DOTNET_GCConserveMemory=9 \
    MALLOC_ARENA_MAX=2 \
    MALLOC_TRIM_THRESHOLD_=65536

EXPOSE 8090
VOLUME ["/data"]

# Runs as root on purpose: it needs the host Docker socket (root:docker 0660, host-specific GID) and existing
# /data volumes are root-owned. See .trivyignore.yaml (DS-0002). Self-probe of /api/auth/status, no shell/curl needed.
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD ["./Corvus.Api", "--healthcheck"]

ENTRYPOINT ["./Corvus.Api"]
