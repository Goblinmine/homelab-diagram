# syntax=docker/dockerfile:1
# Homelab Diagram for self-hosting: the editor (Blazor WebAssembly) and its small server in hosted mode, on port 8080.
# The editor runs in each visitor's browser and keeps the diagrams there; the server only serves the files.
#
#   docker buildx build -t homelab-diagram .                                    (BuildKit, as docker buildx has it)
#   docker buildx build --platform linux/amd64,linux/arm64 --build-arg VERSION=0.3.0 -t homelab-diagram .
#   docker run -d -p 8080:8080 homelab-diagram
#
# The build stage runs on the build machine's own platform and publishes for the target's (no emulation); the
# result runs on the chiseled ASP.NET Core image: no shell, no package manager, a non-root user.
# The release workflow builds and pushes ghcr.io/goblinmine/homelab-diagram (.github/workflows/image.yml).

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG TARGETARCH
WORKDIR /src

# restore first, so this layer stays cached while only the code changes
COPY Directory.Build.props ./
COPY src/HomelabDiagram.Core/HomelabDiagram.Core.csproj src/HomelabDiagram.Core/
COPY src/HomelabDiagram.App/HomelabDiagram.App.csproj src/HomelabDiagram.App/
COPY src/HomelabDiagram.Server/HomelabDiagram.Server.csproj src/HomelabDiagram.Server/
RUN dotnet restore src/HomelabDiagram.Server -a "$TARGETARCH"

COPY src/ src/
# embedded in the editor: the example labs and the project file's schema
COPY examples/ examples/
COPY schema/ schema/

# VERSION as in scripts/publish.sh: the full one (0.3.0, 0.3.0-rc.1) is shown in the editor and /api/ping,
# its numbers (0.3.0) are the assembly version
ARG VERSION=0.0.0-dev
RUN NUMERIC="${VERSION%%[-+]*}" \
 && if ! echo "$NUMERIC" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$'; then \
      echo "VERSION must start with three numbers (0.2.1), not '$VERSION'" >&2; exit 1; fi \
 && dotnet publish src/HomelabDiagram.Server -c Release -a "$TARGETARCH" --no-self-contained --no-restore \
      -p:PublishSingleFile=false -p:DebugType=none \
      -p:Version="$NUMERIC" -p:InformationalVersion="$VERSION" -p:IncludeSourceRevisionInInformationalVersion=false \
      -o /app --nologo \
 && rm -f /app/*.pdb /app/*.xml /app/appsettings.Development.json

FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled
ARG VERSION=0.0.0-dev
LABEL org.opencontainers.image.title="Homelab Diagram" \
      org.opencontainers.image.description="Network diagrams for your homelab: a browser editor that knows switch ports, VLANs and containers. Diagrams stay in each visitor's browser." \
      org.opencontainers.image.source="https://github.com/Goblinmine/homelab-diagram" \
      org.opencontainers.image.url="https://github.com/Goblinmine/homelab-diagram" \
      org.opencontainers.image.version="$VERSION" \
      org.opencontainers.image.licenses="MIT"
WORKDIR /app
COPY --from=build /app ./
COPY LICENSE ./
# the image's non-root user "app" (uid 1654); the files stay root's, so the server can't change them
USER $APP_UID
# ASPNETCORE_HTTP_PORTS=8080 comes from the base image; --hosted: no browser, no shutdown after the last tab
EXPOSE 8080
ENTRYPOINT ["./HomelabDiagram.Server", "--hosted"]
