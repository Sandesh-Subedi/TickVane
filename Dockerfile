# syntax=docker/dockerfile:1.7
# One Dockerfile for all .NET services:  docker build --build-arg SERVICE=Gateway -t marketintel/gateway .
ARG DOTNET_VERSION=10.0

# The SDK stage runs on the build machine's native arch and cross-compiles for the target, so arm64
# (Graviton) images build fast on x64 CI runners without QEMU emulation.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
ARG SERVICE
ARG TARGETARCH
WORKDIR /src

# Restore first, using only project files, so the layer is cached until dependencies change.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/BuildingBlocks/MarketIntel.Domain/*.csproj src/BuildingBlocks/MarketIntel.Domain/
COPY src/BuildingBlocks/MarketIntel.Contracts/*.csproj src/BuildingBlocks/MarketIntel.Contracts/
COPY src/BuildingBlocks/MarketIntel.Infrastructure/*.csproj src/BuildingBlocks/MarketIntel.Infrastructure/
COPY src/Services/MarketIntel.${SERVICE}/*.csproj src/Services/MarketIntel.${SERVICE}/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet restore src/Services/MarketIntel.${SERVICE}/MarketIntel.${SERVICE}.csproj -a $TARGETARCH

COPY src/ src/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish src/Services/MarketIntel.${SERVICE}/MarketIntel.${SERVICE}.csproj \
      -c Release -o /app --no-restore -a $TARGETARCH -p:UseAppHost=false

# Runtime: minimal ASP.NET image, non-root user, read-only friendly, no SDK or source.
# (Ubuntu "noble" rather than chiseled because librdkafka needs a few system libraries.)
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-noble AS runtime
ARG SERVICE
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_gcServer=1 \
    SERVICE_DLL=MarketIntel.${SERVICE}.dll
WORKDIR /app
COPY --from=build --chown=root:root /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$SERVICE_DLL\""]
