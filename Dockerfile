# Satu image untuk API dan halaman. Environment variable ada di docs/deploy.md.
FROM node:24-alpine AS frontend
WORKDIR /src
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY backend/KaZ.Api/KaZ.Api.csproj KaZ.Api/
RUN dotnet restore KaZ.Api
COPY backend/KaZ.Api/ KaZ.Api/
RUN dotnet publish KaZ.Api -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=backend /app ./
COPY --from=frontend /src/dist ./wwwroot
# Folder kunci token harus bisa ditulis oleh pengguna tanpa hak root.
RUN mkdir /keys && chown $APP_UID /keys
ENV DataProtection__KeysPath=/keys
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "KaZ.Api.dll"]
