FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/backend/TeamTrace.Api/TeamTrace.Api.csproj src/backend/TeamTrace.Api/
COPY src/backend/TeamTrace.Application/TeamTrace.Application.csproj src/backend/TeamTrace.Application/
COPY src/backend/TeamTrace.Domain/TeamTrace.Domain.csproj src/backend/TeamTrace.Domain/
COPY src/backend/TeamTrace.Infrastructure/TeamTrace.Infrastructure.csproj src/backend/TeamTrace.Infrastructure/
RUN dotnet restore src/backend/TeamTrace.Api/TeamTrace.Api.csproj

COPY src/backend src/backend
RUN dotnet publish src/backend/TeamTrace.Api/TeamTrace.Api.csproj --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
USER $APP_UID
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TeamTrace.Api.dll"]

