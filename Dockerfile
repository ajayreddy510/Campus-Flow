# Builds and runs the API. Used by Render.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/CampusFlow.Shared/CampusFlow.Shared.csproj src/CampusFlow.Shared/
COPY src/CampusFlow.Api/CampusFlow.Api.csproj src/CampusFlow.Api/
RUN dotnet restore src/CampusFlow.Api/CampusFlow.Api.csproj
COPY src/CampusFlow.Shared src/CampusFlow.Shared
COPY src/CampusFlow.Api src/CampusFlow.Api
RUN dotnet publish src/CampusFlow.Api/CampusFlow.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Render sets PORT; 8080 is the default everywhere else.
ENV PORT=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CampusFlow.Api.dll"]
