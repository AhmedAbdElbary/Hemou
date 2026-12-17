FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:046c6df62a10abcd536338aeefa0aba0faa63d028f35250e50ef62feb2a034db AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/Hemou.MockInternalApi/Hemou.MockInternalApi.csproj src/Hemou.MockInternalApi/

RUN dotnet restore src/Hemou.MockInternalApi/Hemou.MockInternalApi.csproj

COPY src/Hemou.MockInternalApi/ src/Hemou.MockInternalApi/
RUN dotnet publish src/Hemou.MockInternalApi/Hemou.MockInternalApi.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:8f53668f73aeeaa7a97b2306c11c982889bbb9e2f30f2054e791ebc42658aa1c AS runtime
WORKDIR /app

USER $APP_UID
COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080

HEALTHCHECK --interval=10s --timeout=5s --start-period=15s --retries=5 \
    CMD ["bash", "-c", "echo > /dev/tcp/127.0.0.1/8080"]

ENTRYPOINT ["dotnet", "Hemou.MockInternalApi.dll"]
