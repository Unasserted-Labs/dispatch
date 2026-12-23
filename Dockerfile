FROM node:22-bookworm-slim AS web
WORKDIR /web
COPY src/Dispatch.Web/package*.json ./
RUN npm ci --no-audit --no-fund
COPY src/Dispatch.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Build.props global.json ./
COPY src/ src/
COPY --from=web /web/dist src/Dispatch.Web/dist
RUN dotnet publish src/Dispatch.Api -c Release -p:DispatchEmbedUi=true -p:DispatchHeadless=true -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out/ ./
ENV Dispatch__DataDirectory=/data
RUN mkdir -p /data && chown app:app /data
USER app
EXPOSE 8443
ENTRYPOINT ["dotnet","Dispatch.Api.dll","--no-browser"]
