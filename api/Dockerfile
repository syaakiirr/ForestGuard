# Build context: repository root (needs data/reference for the state-boundary seed).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY api/ForestGuard.Api/ForestGuard.Api.csproj ForestGuard.Api/
RUN dotnet restore ForestGuard.Api/ForestGuard.Api.csproj
COPY api/ForestGuard.Api/ ForestGuard.Api/
RUN dotnet publish ForestGuard.Api/ForestGuard.Api.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out .
COPY data/reference /app/data/reference
# Named volumes inherit this ownership, so the non-root user can write object storage.
RUN mkdir -p /data/objects && chown app:app /data/objects
ENV ASPNETCORE_URLS=http://+:8080 \
    Seed__StateBoundaryPath=/app/data/reference/pahang_boundary.geojson \
    Storage__RootPath=/data/objects
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "ForestGuard.Api.dll"]
