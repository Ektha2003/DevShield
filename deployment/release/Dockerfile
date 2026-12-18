# Administrator-installed build recipe. No instructions or scripts from the archive run here.
FROM node:26-bookworm-slim AS scanner
RUN cp -L /usr/lib/*-linux-gnu/libatomic.so.1 /tmp/libatomic.so.1
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
WORKDIR /app
COPY --from=scanner /tmp/libatomic.so.1 /usr/local/lib/libatomic.so.1
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/* && ldconfig
COPY --from=scanner /usr/local/bin/node /usr/local/bin/node
COPY analyzer/ /opt/devshield/typescript-analyzer/
COPY api/ /app/
ENV ASPNETCORE_HTTP_PORTS=8080 Scan__TypeScriptToolPath=/opt/devshield/typescript-analyzer/index.mjs
USER $APP_UID
RUN test "$(id -u)" = 1654 && node --version && dotnet --list-runtimes | grep -q 'Microsoft.AspNetCore.App 10\.'
EXPOSE 8080
ENTRYPOINT ["dotnet","DevShield.API.dll"]
