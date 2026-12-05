FROM node:24-bookworm-slim AS mermaid
WORKDIR /src
COPY src/SBrain.Vault/Diagrams/Engine/package.json src/SBrain.Vault/Diagrams/Engine/package-lock.json ./
RUN npm ci --ignore-scripts

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY SBrain.sln SBrain.sln
COPY src src
COPY tests tests
COPY --from=mermaid /src/node_modules src/SBrain.Vault/Diagrams/Engine/node_modules
RUN dotnet publish src/SBrain.Service/SBrain.Service.csproj -c Release -o /app/publish --nologo
RUN mkdir -p /mermaid \
    && cp src/SBrain.Vault/Diagrams/Engine/package.json /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/config.mjs /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/render.mjs /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/validator.mjs /mermaid/ \
    && cp src/SBrain.Vault/Diagrams/Engine/package-lock.json /mermaid/ \
    && cp -a src/SBrain.Vault/Diagrams/Engine/node_modules /mermaid/node_modules

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends git openssh-client ca-certificates openssl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
COPY --from=build /mermaid /app/mermaid
COPY --from=mermaid /usr/local/bin/node /usr/local/bin/node
COPY docker/docker-entrypoint.sh /usr/local/bin/sbrain-entrypoint
COPY deploy/docker-demo/vault /demo-source
COPY deploy/docker-demo/owner-password.txt /run/secrets/owner-password
RUN mkdir -p /https /config /data && openssl req -x509 -nodes -newkey rsa:2048 \
      -keyout /https/key.pem -out /https/cert.pem -subj "/CN=localhost" \
      -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" -days 30 >/dev/null 2>&1 \
    && openssl pkcs12 -export -out /https/sbrain.pfx -inkey /https/key.pem -in /https/cert.pem \
      -passout pass:sbrain-local-demo >/dev/null 2>&1 \
    && chmod 0755 /usr/local/bin/sbrain-entrypoint \
    && sed -i 's/\r$//' /usr/local/bin/sbrain-entrypoint \
    && rm -f /https/key.pem /https/cert.pem
ENV ASPNETCORE_URLS=https://+:8443 \
    ASPNETCORE_Kestrel__Certificates__Default__Path=/https/sbrain.pfx \
    ASPNETCORE_Kestrel__Certificates__Default__Password=sbrain-local-demo \
    SBRAIN_Docker=1 \
    SBrain__Docker=1 \
    SBrain__ConfigDirectory=/config \
    SBrain__DataDirectory=/data \
    SBrain__MermaidDirectory=/app/mermaid
EXPOSE 8443
ENTRYPOINT ["/usr/local/bin/sbrain-entrypoint"]
