FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Zapper_Technical_Test.csproj", "."]
RUN dotnet restore "./Zapper_Technical_Test.csproj"
COPY . .
RUN dotnet publish "./Zapper_Technical_Test.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false --no-restore

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
# Non-root user (built into the .NET 8 images).
USER $APP_UID
ENTRYPOINT ["dotnet", "Zapper_Technical_Test.dll"]
