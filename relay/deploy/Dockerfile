# Multi-stage production Dockerfile for Synora.Relay (.NET 10)
# Build from repository root: docker build -f relay/deploy/Dockerfile -t synora-relay:0.2.0 .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY relay/src/Synora.Relay/Synora.Relay.csproj relay/src/Synora.Relay/
RUN dotnet restore relay/src/Synora.Relay/Synora.Relay.csproj
COPY relay/src/Synora.Relay/ relay/src/Synora.Relay/
RUN dotnet publish relay/src/Synora.Relay/Synora.Relay.csproj -c Release -o /app/publish /p:UseAppHost=false \
    && rm -f /app/publish/appsettings.Development.json

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir -p /var/lib/synora-relay && chown -R $APP_UID:$APP_UID /var/lib/synora-relay
COPY --from=build /app/publish .
COPY relay/deploy/appsettings.Production.json ./appsettings.Production.json

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:5080 \
    Relay__StorageFilePath=/var/lib/synora-relay/relay-state.json \
    Relay__AllowInsecureHttpForDevelopment=false

USER $APP_UID
EXPOSE 5080
VOLUME ["/var/lib/synora-relay"]

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD ["dotnet", "Synora.Relay.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "Synora.Relay.dll"]
