# Tek dosyadan üç imaj: web (arayüz + API), gateway (modem servisi), backup (yedekleme).

FROM node:24-slim AS arayuz
WORKDIR /src
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS derleme
WORKDIR /src
COPY src/ src/
RUN dotnet publish src/Lumo.Api -c Release -o /yayin/api \
 && dotnet publish src/Lumo.Gateway -c Release -o /yayin/gateway

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS web
WORKDIR /app
COPY --from=derleme /yayin/api ./
COPY --from=arayuz /src/dist ./wwwroot
ENV ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=60s --retries=5 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -1 <&3 | grep -q ' 200'"]
ENTRYPOINT ["dotnet", "Lumo.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS gateway
WORKDIR /app
COPY --from=derleme /yayin/gateway ./
ENV DOTNET_ENVIRONMENT=Production
USER $APP_UID
EXPOSE 1071
HEALTHCHECK --interval=30s --timeout=5s --start-period=90s --retries=5 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/${MODEM_PORT:-1071}"]
ENTRYPOINT ["dotnet", "Lumo.Gateway.dll"]

FROM postgres:16 AS backup
COPY scripts/backup.sh /usr/local/bin/backup.sh
RUN sed -i 's/\r$//' /usr/local/bin/backup.sh && chmod +x /usr/local/bin/backup.sh && mkdir /yedek && chown postgres:postgres /yedek
USER postgres
VOLUME /yedek
ENTRYPOINT ["/usr/local/bin/backup.sh"]
