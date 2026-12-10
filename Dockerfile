FROM node:22-bookworm-slim AS frontend-build
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
WORKDIR /src
COPY backend/LectureFlow.Api/LectureFlow.Api.csproj backend/LectureFlow.Api/
RUN dotnet restore backend/LectureFlow.Api/LectureFlow.Api.csproj
COPY backend/LectureFlow.Api/ backend/LectureFlow.Api/
COPY --from=frontend-build /src/frontend/dist/ backend/LectureFlow.Api/wwwroot/
RUN dotnet publish backend/LectureFlow.Api/LectureFlow.Api.csproj --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16 AS runtime
WORKDIR /app
RUN dotnet --list-runtimes | grep -F 'Microsoft.AspNetCore.App 10.0.16 '
COPY --from=api-build /app/publish/ ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    PORT=10000
EXPOSE 10000
USER $APP_UID
ENTRYPOINT ["sh", "-c", "exec dotnet LectureFlow.Api.dll --urls http://0.0.0.0:${PORT:-10000}"]
