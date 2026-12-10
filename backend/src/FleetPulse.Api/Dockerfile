FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/FleetPulse.Api/FleetPulse.Api.csproj src/FleetPulse.Api/
RUN dotnet restore src/FleetPulse.Api/FleetPulse.Api.csproj
COPY src/FleetPulse.Api/ src/FleetPulse.Api/
RUN dotnet publish src/FleetPulse.Api/FleetPulse.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "FleetPulse.Api.dll"]
