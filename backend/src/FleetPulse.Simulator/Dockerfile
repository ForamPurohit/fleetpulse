FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/FleetPulse.Simulator/ src/FleetPulse.Simulator/
RUN dotnet publish src/FleetPulse.Simulator/FleetPulse.Simulator.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
COPY --from=build /app .
USER app
ENTRYPOINT ["dotnet", "FleetPulse.Simulator.dll"]
