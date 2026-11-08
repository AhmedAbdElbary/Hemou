FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/Hemou.SharedKernel/Hemou.SharedKernel.csproj src/Hemou.SharedKernel/
COPY src/Hemou.Domain/Hemou.Domain.csproj src/Hemou.Domain/
COPY src/Hemou.Application/Hemou.Application.csproj src/Hemou.Application/
COPY src/Hemou.Infrastructure/Hemou.Infrastructure.csproj src/Hemou.Infrastructure/
COPY src/Hemou.Api/Hemou.Api.csproj src/Hemou.Api/

RUN dotnet restore src/Hemou.Api/Hemou.Api.csproj

COPY src/ src/
RUN dotnet publish src/Hemou.Api/Hemou.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN mkdir -p /app/data/blobs && chown -R app:app /app
USER app

COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "Hemou.Api.dll"]
