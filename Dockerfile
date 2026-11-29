# One Dockerfile for every service: docker build --build-arg PROJECT=FactoryPulse.Inventory .
ARG DOTNET_VERSION=9.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
ARG PROJECT
WORKDIR /src

# Restore first so the package layer is cached until a .csproj changes.
COPY Directory.Build.props ./
COPY src/FactoryPulse.Contracts/FactoryPulse.Contracts.csproj src/FactoryPulse.Contracts/
COPY src/FactoryPulse.ServiceDefaults/FactoryPulse.ServiceDefaults.csproj src/FactoryPulse.ServiceDefaults/
COPY src/${PROJECT}/${PROJECT}.csproj src/${PROJECT}/
RUN dotnet restore src/${PROJECT}/${PROJECT}.csproj

COPY src/ src/
RUN dotnet publish src/${PROJECT}/${PROJECT}.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS runtime
ARG PROJECT
ENV APP_DLL=${PROJECT}.dll
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080 8081
ENTRYPOINT ["sh", "-c", "exec dotnet $APP_DLL"]
