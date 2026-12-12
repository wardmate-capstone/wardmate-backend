FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/BuildingBlocks/WardMate.Auditing/ src/BuildingBlocks/WardMate.Auditing/
COPY src/Services/WardMate.Services.AIOCR/ src/Services/WardMate.Services.AIOCR/
COPY src/BuildingBlocks/WardMate.SharedKernel/ src/BuildingBlocks/WardMate.SharedKernel/
COPY src/BuildingBlocks/WardMate.RuntimeSettings/ src/BuildingBlocks/WardMate.RuntimeSettings/
RUN dotnet publish src/Services/WardMate.Services.AIOCR/WardMate.Services.AIOCR.API/WardMate.Services.AIOCR.API.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "WardMate.Services.AIOCR.API.dll"]
