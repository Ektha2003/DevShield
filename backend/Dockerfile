FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY backend/ backend/
RUN dotnet publish backend/DevShield.API/DevShield.API.csproj -c Release -o /app

FROM node:26-bookworm-slim AS analyzer
WORKDIR /analyzer
RUN cp -L /usr/lib/*-linux-gnu/libatomic.so.1 /tmp/libatomic.so.1
COPY tools/typescript-analyzer/package*.json ./
RUN npm ci --omit=dev --ignore-scripts
COPY tools/typescript-analyzer/index.mjs ./

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
WORKDIR /app
COPY --from=build /app .
COPY --from=analyzer /tmp/libatomic.so.1 /usr/local/lib/libatomic.so.1
RUN ldconfig
COPY --from=analyzer /usr/local/bin/node /usr/local/bin/node
COPY --from=analyzer /analyzer /opt/devshield/typescript-analyzer
ENV Scan__TypeScriptToolPath=/opt/devshield/typescript-analyzer/index.mjs
USER $APP_UID
RUN echo '{"files":[{"path":"smoke.ts","text":"export function smoke() {}"}],"maxNodes":10,"maxEdges":10}' \
    | node "$Scan__TypeScriptToolPath" | grep -F '"label":"smoke"'
EXPOSE 8080
ENTRYPOINT ["dotnet", "DevShield.API.dll"]
