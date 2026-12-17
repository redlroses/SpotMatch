FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY Directory.Build.props .editorconfig SpotMatch.sln ./
COPY src/SpotMatch.Contracts/SpotMatch.Contracts.csproj src/SpotMatch.Contracts/
COPY src/SpotMatch.Media/SpotMatch.Media.csproj src/SpotMatch.Media/
COPY src/SpotMatch.ServiceDefaults/SpotMatch.ServiceDefaults.csproj src/SpotMatch.ServiceDefaults/
COPY src/SpotMatch.Api/SpotMatch.Api.csproj src/SpotMatch.Api/

RUN dotnet restore src/SpotMatch.Api/SpotMatch.Api.csproj

COPY src/SpotMatch.Contracts/ src/SpotMatch.Contracts/
COPY src/SpotMatch.Media/ src/SpotMatch.Media/
COPY src/SpotMatch.ServiceDefaults/ src/SpotMatch.ServiceDefaults/
COPY src/SpotMatch.Api/ src/SpotMatch.Api/

RUN dotnet publish src/SpotMatch.Api/SpotMatch.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app

RUN apt-get update && \
    apt-get install -y --no-install-recommends libglib2.0-0 libexpat1 && \
    rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "SpotMatch.Api.dll"]
