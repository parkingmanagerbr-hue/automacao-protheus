FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Api/IntegracaoProtheusParadigma.Api.csproj Api/
RUN dotnet restore Api/IntegracaoProtheusParadigma.Api.csproj
COPY src/Api/ Api/
RUN dotnet publish Api/IntegracaoProtheusParadigma.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "IntegracaoProtheusParadigma.Api.dll"]
