FROM node:26-bookworm-slim AS scanner
WORKDIR /scanner
COPY analyzer/package*.json ./
RUN npm ci --omit=dev --ignore-scripts --no-fund --no-audit
COPY analyzer/index.mjs ./

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
WORKDIR /app
COPY --from=scanner /usr/local/bin/node /usr/local/bin/node
COPY --from=scanner /scanner /opt/devshield/typescript-analyzer
COPY api/ ./
RUN chmod -R a-w /app
ENV ASPNETCORE_HTTP_PORTS=8080 Scan__TypeScriptToolPath=/opt/devshield/typescript-analyzer/index.mjs
USER $APP_UID
RUN test "$(id -u)" = 1654 && dotnet --list-runtimes | grep -q 'Microsoft.AspNetCore.App 10\.' && node --version
EXPOSE 8080
ENTRYPOINT ["dotnet","DevShield.API.dll"]
