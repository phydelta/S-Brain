FROM node:24-bookworm-slim AS mermaid
WORKDIR /src
COPY src/SBrain.Vault/Diagrams/Engine/package.json src/SBrain.Vault/Diagrams/Engine/package-lock.json ./
RUN npm ci --ignore-scripts

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY SBrain.sln SBrain.sln
COPY nuget.config nuget.config
COPY src src
COPY --from=mermaid /src/node_modules src/SBrain.Vault/Diagrams/Engine/node_modules
RUN dotnet publish src/SBrain.Service/SBrain.Service.csproj -c Release -o /app/publish --nologo
# Proceso MCP para cada plataforma (DEP-014, DEP-033). Una sola restauración permite publicar varias a la vez.
RUN rids="win-x64 win-arm64 osx-x64 osx-arm64 linux-x64 linux-arm64" \
    && dotnet restore src/SBrain.Mcp/SBrain.Mcp.csproj -p:SelfContained=true \
        "-p:RuntimeIdentifiers=\"$(echo $rids | tr ' ' ';')\"" \
    && echo $rids | xargs -n 1 -P 3 sh -c 'dotnet publish src/SBrain.Mcp/SBrain.Mcp.csproj -c Release -r "$0" \
        --no-restore -p:DebugType=none -o "/mcp/$0" --nologo || exit 255'
RUN mkdir -p /mermaid \
    && cp src/SBrain.Vault/Diagrams/Engine/package.json /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/config.mjs /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/render.mjs /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/validator.mjs /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/package-lock.json /mermaid/ \
    && cp -a src/SBrain.Vault/Diagrams/Engine/node_modules /mermaid/node_modules

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends git git-lfs openssh-client ca-certificates curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
COPY --from=build /mermaid /app/mermaid
COPY --from=build /mcp /app/mcp
COPY --from=mermaid /usr/local/bin/node /usr/local/bin/node
COPY docker/demo-entrypoint.sh /usr/local/bin/sbrain-demo
COPY docker/sbrain.sh /usr/local/bin/sbrain
COPY deploy/docker-demo/vault /demo-source
RUN chmod 0755 /usr/local/bin/sbrain-demo /usr/local/bin/sbrain \
    && sed -i 's/\r$//' /usr/local/bin/sbrain-demo /usr/local/bin/sbrain \
    && mkdir -p /config /data /backups /run/secrets \
    && groupadd --gid 10001 sbrain \
    && useradd --uid 10001 --gid sbrain --no-create-home --home-dir /app sbrain \
    && chown sbrain:sbrain /data /backups
ENV SBRAIN_Docker=1 \
    SBrain__Docker=1 \
    SBrain__ConfigDirectory=/config \
    SBrain__DataDirectory=/data \
    SBrain__MermaidDirectory=/app/mermaid \
    SBrain__McpDirectory=/app/mcp
LABEL org.opencontainers.image.title="S-Brain" \
      org.opencontainers.image.version="1.0.0-rc.1"
EXPOSE 8443 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD curl -kf https://127.0.0.1:8443/api/v1/status || curl -f http://127.0.0.1:8080/api/v1/status
USER 10001:10001
# La demostración se activa de forma expresa, con sbrain-demo como punto de entrada (compose.yaml).
ENTRYPOINT ["dotnet", "/app/SBrain.Service.dll"]
