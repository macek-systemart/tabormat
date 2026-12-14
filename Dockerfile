# Jeden image Tabormatu: API servíruje i frontend (Blazor WebAssembly), jeden origin, jeden proces (docs/ARCHITECTURE.md §9).
#   docker build -t tabormat .                                            (architektura stroje)
#   docker buildx build --platform linux/amd64,linux/arm64 -t tabormat .  (multi-arch)
# Tailwind CSS a publish běží na nativní platformě buildu ($BUILDPLATFORM) a cross-kompilují pro $TARGETARCH, takže multi-arch build neemuluje
# dotnet publish přes QEMU (emuluje se jen apt-get v poslední stage). Výstup WASM frontendu je na architektuře nezávislý.
FROM --platform=$BUILDPLATFORM node:22-alpine AS css
WORKDIR /src/src/Tabormat.Frontend
COPY src/Tabormat.Frontend/package.json src/Tabormat.Frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/Tabormat.Frontend/ ./
RUN npx @tailwindcss/cli -i Styles/app.css -o wwwroot/css/app.css --minify

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# TARGETARCH Dockeru (amd64, arm64) není architektura dotnetu (x64, arm64).
RUN case "$TARGETARCH" in amd64) echo x64 ;; arm64) echo arm64 ;; *) echo "nepodporovaná architektura: $TARGETARCH" >&2; exit 1 ;; esac > /dotnet-arch

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Tabormat.Api/Tabormat.Api.csproj src/Tabormat.Api/
COPY src/Tabormat.Application/Tabormat.Application.csproj src/Tabormat.Application/
COPY src/Tabormat.Domain/Tabormat.Domain.csproj src/Tabormat.Domain/
COPY src/Tabormat.Frontend/Tabormat.Frontend.csproj src/Tabormat.Frontend/
COPY src/Tabormat.Infrastructure/Tabormat.Infrastructure.csproj src/Tabormat.Infrastructure/
COPY src/Tabormat.ServiceDefaults/Tabormat.ServiceDefaults.csproj src/Tabormat.ServiceDefaults/
COPY src/Tabormat.Shared/Tabormat.Shared.csproj src/Tabormat.Shared/
RUN dotnet restore src/Tabormat.Api/Tabormat.Api.csproj -a "$(cat /dotnet-arch)"

COPY src/Tabormat.Api/ src/Tabormat.Api/
COPY src/Tabormat.Application/ src/Tabormat.Application/
COPY src/Tabormat.Domain/ src/Tabormat.Domain/
COPY src/Tabormat.Frontend/ src/Tabormat.Frontend/
COPY src/Tabormat.Infrastructure/ src/Tabormat.Infrastructure/
COPY src/Tabormat.ServiceDefaults/ src/Tabormat.ServiceDefaults/
COPY src/Tabormat.Shared/ src/Tabormat.Shared/
COPY --from=css /src/src/Tabormat.Frontend/wwwroot/css/app.css src/Tabormat.Frontend/wwwroot/css/app.css
# Publish API vloží do wwwroot publish frontendu (cíl PublishFrontendFiles v Tabormat.Api.csproj): index.html s importmapou a otisky souborů.
# GIT_SHA a APP_VERSION až tady: RUN po deklaraci ARG je dědí, takže dřívější deklarace by každým commitem zneplatnila cache restore.
# APP_VERSION (SemVer z tagu vydání, release.yml) přebije <Version> 0.0.0-dev z Directory.Build.props; prázdná nechá výchozí.
ARG GIT_SHA=""
ARG APP_VERSION=""
RUN dotnet publish src/Tabormat.Api/Tabormat.Api.csproj -c Release -a "$(cat /dotnet-arch)" --no-restore --self-contained false -o /app/publish \
    -p:SkipTailwind=true -p:GIT_SHA=$GIT_SHA ${APP_VERSION:+-p:Version=$APP_VERSION}

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# libfontconfig1: QuestPDF. postgresql-client-17: pg_dump záloh v aplikaci; pg_dump musí být stejné nebo vyšší verze než server (Postgres 17),
# Ubuntu má jen 16, proto repozitář PGDG. Nástroje k jeho přidání se hned odstraní.
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl gnupg \
    && install -d /usr/share/postgresql-common/pgdg \
    && curl -fsSL https://www.postgresql.org/media/keys/ACCC4CF8.asc -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc \
    && . /etc/os-release \
    && echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt ${VERSION_CODENAME}-pgdg main" > /etc/apt/sources.list.d/pgdg.list \
    && apt-get update \
    && apt-get install -y --no-install-recommends libfontconfig1 postgresql-client-17 \
    && apt-get purge -y --auto-remove curl gnupg \
    && rm -rf /var/lib/apt/lists/*

# Datová složka instance je svazek /data: nahrané soubory (dokumenty dětí, faktury), vygenerované klíče (secrets.json), setup token a zálohy.
# Patří uživateli `app` (APP_UID 1654 z base image); svazek z hostu ji překryje, takže i host adresář musí patřit uid 1654 (docs/ARCHITECTURE.md §9).
RUN mkdir -p /data/uploads && chown -R $APP_UID:$APP_UID /data
ENV Instance__DataPath=/data \
    FileStorage__BasePath=/data/uploads \
    ASPNETCORE_HTTP_PORTS=8080
VOLUME /data
EXPOSE 8080

COPY --from=build /app/publish .
# Licence komponent třetích stran (tools/gen-third-party-notices.mjs) patří k distribuovaným binárkám.
COPY THIRD-PARTY-NOTICES.md .
USER $APP_UID
# /health = připravenost (databáze); první start po aktualizaci čeká na migrace. Port bere z ASPNETCORE_HTTP_PORTS (u seznamu první), výchozí 8080;
# ASPNETCORE_URLS by ho přebil, proto se v image nenastavuje.
HEALTHCHECK --interval=30s --timeout=5s --start-period=90s --retries=3 \
    CMD ["bash", "-c", "port=${ASPNETCORE_HTTP_PORTS:-8080}; port=${port%%[;,]*}; exec 3<>/dev/tcp/127.0.0.1/$port && printf 'GET /health HTTP/1.0\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]
ENTRYPOINT ["dotnet", "Tabormat.Api.dll"]
