FROM --platform=$BUILDPLATFORM node:22-alpine AS web
WORKDIR /src/web
COPY src/web/package.json src/web/package-lock.json ./
RUN npm ci
COPY src/web/ ./
RUN npm run build -- --outDir /web

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS server
WORKDIR /repo
COPY Directory.Build.props global.json ./
COPY src/ src/
# A release passes its own version. Otherwise the one in Directory.Build.props counts.
ARG VERSION=
RUN dotnet publish src/IrrigationCaddy.Api -c Release -o /app ${VERSION:+-p:Version=$VERSION}
COPY --from=web /web /app/wwwroot

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=server /app ./
RUN mkdir /data && chown $APP_UID /data
ENV DataFolder=/data ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
VOLUME /data
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s CMD ["dotnet", "IrrigationCaddy.Api.dll", "--health-check", "http://localhost:8080/api/health"]
ENTRYPOINT ["dotnet", "IrrigationCaddy.Api.dll"]
