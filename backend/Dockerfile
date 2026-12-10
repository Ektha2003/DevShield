FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY backend/ backend/
RUN dotnet publish backend/DevShield.API/DevShield.API.csproj -c Release -o /app

FROM node:26-bookworm-slim AS analyzer
WORKDIR /analyzer
COPY tools/typescript-analyzer/package*.json ./
RUN npm ci --omit=dev --ignore-scripts
COPY tools/typescript-analyzer/index.mjs ./

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
WORKDIR /app
COPY --from=build /app .
COPY --from=analyzer /usr/local/bin/node /usr/local/bin/node
COPY --from=analyzer /analyzer /opt/devshield/typescript-analyzer
ENV Scan__TypeScriptToolPath=/opt/devshield/typescript-analyzer/index.mjs
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "DevShield.API.dll"]
