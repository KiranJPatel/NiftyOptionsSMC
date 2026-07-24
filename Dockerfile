# syntax=docker/dockerfile:1

# --- Build stage --------------------------------------------------------------------------
# The SDK image's own built-in reference packs satisfy every FrameworkReference in this
# solution without a NuGet restore (verified directly in this project's dev sandbox, which
# has no NuGet access at all — see docs/BUILD-NOTES.md). NuGet.Config at the repo root keeps
# package sources cleared, so this build never attempts an outbound NuGet call regardless of
# what network access the build host actually has.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY NuGet.Config Directory.Build.props NiftyOptionsSMC.sln ./
COPY src/NiftyOptionsSMC.Domain/NiftyOptionsSMC.Domain.csproj src/NiftyOptionsSMC.Domain/
COPY src/NiftyOptionsSMC.Application/NiftyOptionsSMC.Application.csproj src/NiftyOptionsSMC.Application/
COPY src/NiftyOptionsSMC.Infrastructure/NiftyOptionsSMC.Infrastructure.csproj src/NiftyOptionsSMC.Infrastructure/
COPY src/NiftyOptionsSMC.Workers/NiftyOptionsSMC.Workers.csproj src/NiftyOptionsSMC.Workers/
COPY src/NiftyOptionsSMC.Web/NiftyOptionsSMC.Web.csproj src/NiftyOptionsSMC.Web/
COPY tests/NiftyOptionsSMC.Tests/NiftyOptionsSMC.Tests.csproj tests/NiftyOptionsSMC.Tests/

# Restore only (layer-cached across builds as long as the .csproj files above don't change) —
# a no-op network-wise since there are zero <PackageReference> items in this solution, but
# still exercises the same implicit-SDK-reference resolution as a real restore would.
RUN dotnet restore NiftyOptionsSMC.sln

COPY src/ src/
COPY tests/ tests/

# Fails the image build if the test suite regresses — the same "0 warnings, all tests green"
# bar this project holds itself to in every dev session is enforced here too.
RUN dotnet test tests/NiftyOptionsSMC.Tests/NiftyOptionsSMC.Tests.csproj -c Release

RUN dotnet publish src/NiftyOptionsSMC.Web/NiftyOptionsSMC.Web.csproj -c Release -o /app/publish --no-restore

# --- Runtime stage -------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# libsqlite3-0 is the one native dependency this build's zero-NuGet SQLite layer P/Invokes
# against directly (see src/NiftyOptionsSMC.Infrastructure/Persistence/Sqlite/) — the base
# ASP.NET runtime image is not guaranteed to carry it, and forgetting it here is exactly the
# kind of thing that builds fine and fails at container startup, so it's installed explicitly
# rather than assumed. curl is installed only for the HEALTHCHECK directive below.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libsqlite3-0 curl \
    && rm -rf /var/lib/apt/lists/*

# Runs as a non-root user — standard container hardening, and nothing in this app needs root
# (it only writes to its own /app/data and /app/logs, both explicitly chown'd below).
RUN groupadd -r niftyoptionssmc && useradd -r -g niftyoptionssmc niftyoptionssmc

COPY --from=build /app/publish .
RUN mkdir -p /app/data /app/logs && chown -R niftyoptionssmc:niftyoptionssmc /app

USER niftyoptionssmc

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:8080
# Secrets (Alerting__Telegram__BotToken, Diagnostics__ApiKey, ...) are intentionally NOT set
# here — pass them as container environment variables or Docker/Kubernetes secrets at deploy
# time (see README.md's "Secrets" section), never baked into the image.

EXPOSE 8080

VOLUME ["/app/data", "/app/logs"]

HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD curl -f http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "NiftyOptionsSMC.Web.dll"]
