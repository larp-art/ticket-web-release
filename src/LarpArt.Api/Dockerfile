FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080
# pg_dump: Datenbank-Sicherung vor dem Einsetzen von Addon-Paketen (Plugins/AddonUpdates.cs)
RUN apt-get update \
    && apt-get install -y --no-install-recommends postgresql-client \
    && rm -rf /var/lib/apt/lists/*

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/LarpArt.Api/LarpArt.Api.csproj", "src/LarpArt.Api/"]
COPY ["src/LarpArt.Application/LarpArt.Application.csproj", "src/LarpArt.Application/"]
COPY ["src/LarpArt.Infrastructure/LarpArt.Infrastructure.csproj", "src/LarpArt.Infrastructure/"]
COPY ["src/LarpArt.Domain/LarpArt.Domain.csproj", "src/LarpArt.Domain/"]
COPY ["nuget.config", "."]
RUN dotnet restore "src/LarpArt.Api/LarpArt.Api.csproj"

COPY . .
WORKDIR "/src/src/LarpArt.Api"
# Version: von außen (CI: Branch und Commit), sonst aus VERSION (Release-Klone), sonst "dev". .git ist nicht im Build-Kontext.
ARG APP_VERSION=
RUN V="$APP_VERSION"; \
    if [ -z "$V" ] && [ -f /src/VERSION ]; then V="$(tr -d '[:space:]' < /src/VERSION)"; fi; \
    V="${V#v}"; [ -n "$V" ] || V="dev"; \
    echo "Version: $V"; \
    dotnet publish -c Release -o /app/publish -p:InformationalVersion="$V"

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "LarpArt.Api.dll"]
