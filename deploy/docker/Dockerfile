# Imagen de desarrollo local de Studio Portal (API + cliente Angular servido en el mismo origen).
FROM node:22-bookworm-slim AS web
WORKDIR /src/src/Studio.Portal.Web
COPY src/Studio.Portal.Web/package*.json ./
RUN npm ci
COPY src/Studio.Portal.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
COPY --from=web /src/src/Studio.Portal.Api/wwwroot ./src/Studio.Portal.Api/wwwroot
RUN dotnet publish src/Studio.Portal.Api -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Studio.Portal.Api.dll"]
