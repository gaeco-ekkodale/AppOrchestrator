# Build context: repository root (Directory.Build.props and Directory.Packages.props live there).
#   docker build -f Server/Api/Dockerfile .
# The matching Server/Api/Dockerfile.dockerignore keeps the context small.

# Basis-Image für die Laufzeit (.NET 10 images are Ubuntu 24.04 "noble" based)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:80
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 80

# Build-Stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Kopiere alle Projektdateien für bessere Layer-Caching
COPY Directory.Build.props Directory.Packages.props ./
COPY Server/Api/Api.csproj Server/Api/
COPY Server/Infrastructure/Infrastructure.csproj Server/Infrastructure/
COPY Server/Domain/Domain.csproj Server/Domain/
COPY Server/Abstractions/Abstractions.csproj Server/Abstractions/
COPY Server/Module.Mfe/Module.Mfe.csproj Server/Module.Mfe/
COPY Server/Module.Platform/Module.Platform.csproj Server/Module.Platform/

# Restore Abhängigkeiten für alle Projekte
RUN dotnet restore Server/Api/Api.csproj

# Kopiere den restlichen Source Code
COPY Server/Api/ Server/Api/
COPY Server/Infrastructure/ Server/Infrastructure/
COPY Server/Domain/ Server/Domain/
COPY Server/Abstractions/ Server/Abstractions/
COPY Server/Module.Mfe/ Server/Module.Mfe/
COPY Server/Module.Platform/ Server/Module.Platform/

# Build das API-Projekt
WORKDIR /src/Server/Api
RUN dotnet build Api.csproj -c Release -o /app/build

# Publish-Stage
FROM build AS publish
RUN dotnet publish Api.csproj -c Release -o /app/publish /p:UseAppHost=false

# Final-Stage für das Produktions-Image
FROM base AS final
WORKDIR /app

# Install Docker CLI + Compose plugin so the API can run "docker compose" commands
# against the host Docker daemon mounted via /var/run/docker.sock.
# The base image is Ubuntu, so the Docker apt repository for Ubuntu is used.
RUN apt-get update && \
    apt-get install -y --no-install-recommends ca-certificates curl gnupg && \
    install -m 0755 -d /etc/apt/keyrings && \
    curl -fsSL https://download.docker.com/linux/ubuntu/gpg | gpg --dearmor -o /etc/apt/keyrings/docker.gpg && \
    chmod a+r /etc/apt/keyrings/docker.gpg && \
    echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.gpg] \
        https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "${UBUNTU_CODENAME:-$VERSION_CODENAME}") stable" \
        > /etc/apt/sources.list.d/docker.list && \
    apt-get update && \
    apt-get install -y --no-install-recommends docker-ce-cli docker-compose-plugin && \
    apt-get clean && rm -rf /var/lib/apt/lists/*

# Kopiere den publish-Ordner aus der vorherigen Stage
COPY --from=publish /app/publish .

# Startet die Anwendung
ENTRYPOINT ["dotnet", "Gaeco.AppOrchestrator.Api.dll"]
