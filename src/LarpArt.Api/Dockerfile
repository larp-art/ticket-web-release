FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080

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
RUN dotnet publish -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "LarpArt.Api.dll"]
