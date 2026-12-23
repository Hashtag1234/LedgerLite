FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/LedgerLite.Api/LedgerLite.Api.csproj src/LedgerLite.Api/
COPY src/LedgerLite.Domain/LedgerLite.Domain.csproj src/LedgerLite.Domain/
RUN dotnet restore src/LedgerLite.Api/LedgerLite.Api.csproj

COPY src/LedgerLite.Api/ src/LedgerLite.Api/
COPY src/LedgerLite.Domain/ src/LedgerLite.Domain/
RUN dotnet publish src/LedgerLite.Api/LedgerLite.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN mkdir -p /app/data && chown app:app /app/data
COPY --from=build --chown=app:app /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
VOLUME ["/app/data"]
USER app

ENTRYPOINT ["dotnet", "LedgerLite.Api.dll"]
