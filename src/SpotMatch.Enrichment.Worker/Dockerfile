FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY Directory.Build.props .editorconfig SpotMatch.sln ./
COPY src/SpotMatch.Contracts/SpotMatch.Contracts.csproj src/SpotMatch.Contracts/
COPY src/SpotMatch.Media/SpotMatch.Media.csproj src/SpotMatch.Media/
COPY src/SpotMatch.ServiceDefaults/SpotMatch.ServiceDefaults.csproj src/SpotMatch.ServiceDefaults/
COPY src/SpotMatch.Enrichment.Worker/SpotMatch.Enrichment.Worker.csproj src/SpotMatch.Enrichment.Worker/

RUN dotnet restore src/SpotMatch.Enrichment.Worker/SpotMatch.Enrichment.Worker.csproj

COPY src/SpotMatch.Contracts/ src/SpotMatch.Contracts/
COPY src/SpotMatch.Media/ src/SpotMatch.Media/
COPY src/SpotMatch.ServiceDefaults/ src/SpotMatch.ServiceDefaults/
COPY src/SpotMatch.Enrichment.Worker/ src/SpotMatch.Enrichment.Worker/

RUN dotnet publish src/SpotMatch.Enrichment.Worker/SpotMatch.Enrichment.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app

RUN apt-get update && \
    apt-get install -y --no-install-recommends libglib2.0-0 libexpat1 && \
    rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .
USER $APP_UID

ENTRYPOINT ["dotnet", "SpotMatch.Enrichment.Worker.dll"]
