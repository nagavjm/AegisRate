# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy solution and project files first for better Docker layer caching
COPY AegisRate.sln ./
COPY src/AegisRate.Domain/AegisRate.Domain.csproj src/AegisRate.Domain/
COPY src/AegisRate.Application/AegisRate.Application.csproj src/AegisRate.Application/
COPY src/AegisRate.Infrastructure/AegisRate.Infrastructure.csproj src/AegisRate.Infrastructure/
COPY src/AegisRate.Api/AegisRate.Api.csproj src/AegisRate.Api/
RUN dotnet restore src/AegisRate.Api/AegisRate.Api.csproj

# Copy source and publish
COPY src/ src/
RUN dotnet publish src/AegisRate.Api/AegisRate.Api.csproj -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

COPY --from=build /app/publish .

# Run as non-root user provided by the .NET 8 base image
USER $APP_UID

ENTRYPOINT ["dotnet", "AegisRate.Api.dll"]
