FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/WdsfAnalyzer.Core/WdsfAnalyzer.Core.csproj src/WdsfAnalyzer.Core/
COPY src/WdsfAnalyzer.Web/WdsfAnalyzer.Web.csproj src/WdsfAnalyzer.Web/
RUN dotnet restore src/WdsfAnalyzer.Web/WdsfAnalyzer.Web.csproj
COPY src/ src/
RUN dotnet publish src/WdsfAnalyzer.Web/WdsfAnalyzer.Web.csproj \
    --configuration Release --no-restore --output /publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publish/ ./
RUN mkdir -p App_Data/cache && chown "$APP_UID" App_Data/cache
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "WdsfAnalyzer.Web.dll"]
