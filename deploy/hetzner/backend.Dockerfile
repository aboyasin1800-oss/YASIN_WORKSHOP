FROM mcr.microsoft.com/dotnet/sdk:10.0.401-noble AS build
WORKDIR /src

COPY NuGet.config ./
COPY src/YasinWorkshop.Api/YasinWorkshop.Api.csproj ./src/YasinWorkshop.Api/
RUN dotnet restore ./src/YasinWorkshop.Api/YasinWorkshop.Api.csproj -p:NuGetAudit=false

COPY src/YasinWorkshop.Api ./src/YasinWorkshop.Api
RUN dotnet publish ./src/YasinWorkshop.Api/YasinWorkshop.Api.csproj \
    -c Release \
    -o /out \
    --no-restore \
    -p:NuGetAudit=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.12-noble AS runtime

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates \
        chromium \
        curl \
        fonts-liberation \
        fonts-noto-color-emoji \
        tzdata \
    && rm -rf /var/lib/apt/lists/*

RUN groupadd --gid 10001 yasin \
    && useradd --uid 10001 --gid yasin --create-home --shell /usr/sbin/nologin yasin

WORKDIR /app
COPY --from=build --chown=yasin:yasin /out .

RUN mkdir -p \
        /var/lib/yasin-workshop/app-data \
        /var/lib/yasin-workshop/statements \
        /var/lib/yasin-workshop/pdf-browser \
    && chown -R yasin:yasin /var/lib/yasin-workshop

ENV ASPNETCORE_URLS=http://0.0.0.0:5200 \
    ASPNETCORE_ENVIRONMENT=Production \
    LOCALAPPDATA=/var/lib/yasin-workshop/app-data \
    YASIN_WORKSHOP_STATEMENTS_DIRECTORY=/var/lib/yasin-workshop/statements \
    YASIN_WORKSHOP_PDF_BROWSER=/usr/bin/chromium

USER yasin
EXPOSE 5200

ENTRYPOINT ["dotnet", "YasinWorkshop.Api.dll"]
