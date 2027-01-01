# Plan 002, Step 4 — the ToolBox's HTTP deployment shape.
# Multi-stage: the SDK image (~800MB, compilers and all) builds; only the
# published output moves into the runtime image. Nobody ships their workshop.

# ---------- build stage ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

# Layer-caching choreography: csproj/props files first, then restore, THEN the
# source. Docker reuses cached layers until an input changes — dependency
# manifests change rarely, source changes constantly, so restore (the slow,
# network-bound part) replays from cache on most builds.
COPY Directory.Build.props ./
COPY src/ToolBox.Core/ToolBox.Core.csproj        src/ToolBox.Core/
COPY src/ToolBox.Host/ToolBox.Host.csproj        src/ToolBox.Host/
COPY src/ToolSets/ToolBox.Basics/ToolBox.Basics.csproj src/ToolSets/ToolBox.Basics/
COPY src/ToolSets/ToolBox.Voxel/ToolBox.Voxel.csproj   src/ToolSets/ToolBox.Voxel/
COPY src/ToolSets/ToolBox.Embedded/ToolBox.Embedded.csproj src/ToolSets/ToolBox.Embedded/
COPY src/ToolSets/ToolBox.Paint/ToolBox.Paint.csproj   src/ToolSets/ToolBox.Paint/
COPY src/ToolSets/ToolBox.Friends/ToolBox.Friends.csproj src/ToolSets/ToolBox.Friends/

# ADR-031/033: the SkiaSharp NuGet package carries a native libSkiaSharp for EVERY platform (~150 MB
# that would never load). Publishing for one runtime identifier keeps only that platform's binary, so
# the image carries one. TARGETARCH is set by buildx (amd64 or arm64) and defaults to the build
# machine's architecture for a plain `docker build`. --no-self-contained keeps the aspnet base image.
ARG TARGETARCH
RUN case "${TARGETARCH:-$(dpkg --print-architecture)}" in \
      amd64) echo linux-x64 > /rid ;; \
      arm64) echo linux-arm64 > /rid ;; \
      *) echo "unsupported TARGETARCH '${TARGETARCH}'" >&2; exit 1 ;; \
    esac
RUN dotnet restore src/ToolBox.Host/ToolBox.Host.csproj -r "$(cat /rid)"

COPY src/ ./src/
RUN dotnet publish src/ToolBox.Host/ToolBox.Host.csproj -c Release -o /app --no-restore \
    -r "$(cat /rid)" --no-self-contained

# ---------- runtime stage ----------
# aspnet:10.0 per plan 002 Stage 2 Q3: boring, correct, ~110MB.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

# The aspnet image ships neither curl nor wget (same trap LLM_Monitor hit with
# its slim Python image — its healthcheck went stdlib for this exact reason).
# We install curl for the compose healthcheck; root is required, so this runs
# before the USER directive below.
#
# GitHub Actions runners are Azure-hosted, and the default Ubuntu mirrors
# (archive.ubuntu.com / security.ubuntu.com) are intermittently unreachable from
# there — a real, observed CI failure (every IP for both hosts timed out in one
# actual run), not a config mistake. Point apt at Canonical's Azure-hosted mirror
# instead, which resolves to endpoints Azure-hosted runners can actually reach;
# the `|| true` means a non-matching sed (e.g. this file's own dev machine, which
# uses ports.ubuntu.com) never breaks the build. Retries are kept as a second
# line of defense regardless of which mirror ends up in use.
RUN (sed -i 's|http://archive.ubuntu.com/ubuntu|http://azure.archive.ubuntu.com/ubuntu|g; s|http://security.ubuntu.com/ubuntu|http://azure.archive.ubuntu.com/ubuntu|g' /etc/apt/sources.list.d/*.sources /etc/apt/sources.list 2>/dev/null || true) \
    && apt-get update -o Acquire::Retries=5 \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .

# Container identity: HTTP transport, all interfaces (the compose network needs
# to reach us; "localhost" inside a container means only the container itself).
ENV TOOLBOX_TRANSPORT=http
#
# Bind addresses are explicit configuration (ADR-016): the default is loopback, and a
# container opts in to all interfaces here. Ports keep their defaults (MCP 8080, viewer 8090).
# This replaces ASPNETCORE_URLS, which would otherwise outrank the Ports settings.
ENV TOOLBOX_Ports__Mcp__Address=0.0.0.0
ENV TOOLBOX_Ports__Viewer__Address=0.0.0.0
# The admin token file (issue #36). The non-root user cannot write under /app, where
# LocalApplicationData resolves in this image, so point it at /tmp (always writable, and
# regenerated per container: the admin listener is loopback-only inside the container anyway).
ENV TOOLBOX_Admin__TokenPath=/tmp/toolbox/admin-token
# Desired state and toolset storage (ADR-034: IToolsetStorage is rooted at the folder of this file, so
# Paint's canvas.json and Friends' files land beside it). The default, LocalApplicationData/ToolBox,
# resolves under /app here, which the non-root user cannot write (issue #233). /data is created and
# chowned below, before USER; a named volume mounted there inherits that ownership on first use.
ENV TOOLBOX_Desired__Path=/data/desired-state.json
EXPOSE 8080

# The Voxel toolset's viewer-broadcast WebSocket (VoxelViewerBroadcastService, one fixed
# port, no fallback) — independent of the MCP endpoint above, documentation only
# (EXPOSE doesn't publish anything by itself); an actual compose file still has to add
# its own `ports:` mapping to reach it.
EXPOSE 8090

# Create the state directory while still root, owned by the runtime user.
RUN mkdir -p /data && chown $APP_UID:$APP_UID /data

# Non-root: the .NET images define APP_UID for exactly this line.
USER $APP_UID

ENTRYPOINT ["dotnet", "ToolBox.Host.dll"]
