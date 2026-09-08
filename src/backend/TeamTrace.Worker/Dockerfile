FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json ./
COPY src/backend/TeamTrace.Worker/TeamTrace.Worker.csproj src/backend/TeamTrace.Worker/
COPY src/backend/TeamTrace.Application/TeamTrace.Application.csproj src/backend/TeamTrace.Application/
COPY src/backend/TeamTrace.Domain/TeamTrace.Domain.csproj src/backend/TeamTrace.Domain/
COPY src/backend/TeamTrace.Infrastructure/TeamTrace.Infrastructure.csproj src/backend/TeamTrace.Infrastructure/
RUN dotnet restore src/backend/TeamTrace.Worker/TeamTrace.Worker.csproj

COPY src/backend src/backend
RUN dotnet publish src/backend/TeamTrace.Worker/TeamTrace.Worker.csproj --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final
WORKDIR /app
USER $APP_UID
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TeamTrace.Worker.dll"]

