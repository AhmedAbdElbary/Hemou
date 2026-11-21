FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/Hemou.MockInternalApi/Hemou.MockInternalApi.csproj src/Hemou.MockInternalApi/

RUN dotnet restore src/Hemou.MockInternalApi/Hemou.MockInternalApi.csproj

COPY src/Hemou.MockInternalApi/ src/Hemou.MockInternalApi/
RUN dotnet publish src/Hemou.MockInternalApi/Hemou.MockInternalApi.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

USER app
COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "Hemou.MockInternalApi.dll"]
