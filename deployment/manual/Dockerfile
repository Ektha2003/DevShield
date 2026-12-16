FROM node:26-bookworm-slim AS scanner
WORKDIR /scanner
RUN cp -L /usr/lib/*-linux-gnu/libatomic.so.1 /tmp/libatomic.so.1
COPY analyzer/package*.json ./
RUN npm ci --omit=dev --ignore-scripts --no-fund --no-audit
COPY analyzer/index.mjs ./

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
WORKDIR /app
COPY --from=scanner /tmp/libatomic.so.1 /usr/local/lib/libatomic.so.1
RUN ldconfig
COPY --from=scanner /usr/local/bin/node /usr/local/bin/node
COPY --from=scanner /scanner /opt/devshield/typescript-analyzer
COPY api/ ./
RUN chmod -R a-w /app
ENV ASPNETCORE_HTTP_PORTS=8080 Scan__TypeScriptToolPath=/opt/devshield/typescript-analyzer/index.mjs
USER $APP_UID
RUN test "$(id -u)" = 1654 && dotnet --list-runtimes | grep -q 'Microsoft.AspNetCore.App 10\.'
RUN echo '{"files":[{"path":"smoke.ts","text":"export function smoke() {}"}],"maxNodes":10,"maxEdges":10}' \
    | node "$Scan__TypeScriptToolPath" | grep -F '"label":"smoke"'
EXPOSE 8080
ENTRYPOINT ["dotnet","DevShield.API.dll"]
