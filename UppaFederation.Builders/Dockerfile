FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY UppaFederation.Builders/ UppaFederation.Builders/
COPY UppaFederation.EncryptEFCoreColumn/ UppaFederation.EncryptEFCoreColumn/
COPY UppaFederation.GlobalEnums/ UppaFederation.GlobalEnums/
COPY UppaFederation.KeyVault/ UppaFederation.KeyVault/
COPY UppaFederation.Logger/ UppaFederation.Logger/
COPY UppaFederation.ServiceDefaults/ UppaFederation.ServiceDefaults/
COPY UppaFederation.Shared/ UppaFederation.Shared/

WORKDIR /src/UppaFederation.Builders
RUN dotnet restore UppaFederation.Builders.csproj
RUN mkdir -p /app/publish && dotnet publish UppaFederation.Builders.csproj --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "UppaFederation.Builders.dll"]
