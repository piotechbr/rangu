# API + app do colaborador (PWA). Construir a partir da raiz do repositório:
#   docker build -f src/Rangu.Api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Rangu.slnx ./
COPY src/ src/
RUN dotnet publish src/Rangu.Api/Rangu.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=10000 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    TZ=America/Sao_Paulo
EXPOSE 10000
ENTRYPOINT ["dotnet", "Rangu.Api.dll"]
