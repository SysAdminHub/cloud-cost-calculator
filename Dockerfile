# ---------- Build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first for better layer caching
COPY src/CloudCostCalculator.Shared/CloudCostCalculator.Shared.csproj src/CloudCostCalculator.Shared/
COPY src/CloudCostCalculator.Client/CloudCostCalculator.Client.csproj src/CloudCostCalculator.Client/
COPY src/CloudCostCalculator.Server/CloudCostCalculator.Server.csproj src/CloudCostCalculator.Server/
RUN dotnet restore src/CloudCostCalculator.Server/CloudCostCalculator.Server.csproj

COPY src/ src/
RUN dotnet publish src/CloudCostCalculator.Server/CloudCostCalculator.Server.csproj \
    -c Release -o /app --no-restore

# ---------- Runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080 \
    BOTTLE_APP_DATA_DIR=/data

RUN mkdir -p /data && chown app:app /data
VOLUME /data

COPY --from=build /app .

USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "CloudCostCalculator.Server.dll"]
