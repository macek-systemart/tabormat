#!/usr/bin/env bash
# Přegeneruje OpenAPI dokumenty API: kontrakt frontendu (src/Tabormat.Api/contract/Tabormat.Api.json, D-008) a veřejný popis REST API
# pro klíče (src/Tabormat.Api/contract/Tabormat.Api_rest.json, jen operace s [ApiKeyAllowed]).
#   bash tools/gen-api-client.sh            — jen OpenAPI dokumenty (hlídá gate)
#   bash tools/gen-api-client.sh --client   — navíc NSwag klient frontendu (TabormatApiClient.Generated.cs, hlídá gate full)
set -euo pipefail
cd "$(dirname "$0")/.."

dotnet tool restore >/dev/null
# Generování spouští aplikaci (GetDocument.Insider) bez databáze; podpisový klíč JWT se ověřuje při startu (JwtSettingsValidator),
# proto jednorázový klíč jen pro tento běh. Prostředí Development vypíná fail-fast kontroly konfigurace pro produkční
# prostředí (Frontend:BaseUrl, platební brána — C7), které by běh bez jejich proměnných zastavily; kontrakt na prostředí nezávisí.
ASPNETCORE_ENVIRONMENT=Development JwtSettings__SecretKey="openapi-generation-only-$(date +%s)-not-a-real-signing-key" dotnet build src/Tabormat.Api/Tabormat.Api.csproj -c Release -p:GenerateOpenApi=true -nologo -v q
if [ "${1:-}" = "--client" ]; then
  (cd src/Tabormat.Frontend/ApiClient && dotnet nswag run nswag.json)
  # NSwag píše na Windows CRLF; repo drží LF (.gitattributes), jinak by brána nechala strom „změněný“ a push-main odmítl.
  sed -i 's/$//' src/Tabormat.Frontend/ApiClient/TabormatApiClient.Generated.cs
fi
echo "OK: src/Tabormat.Api/contract/Tabormat.Api.json a Tabormat.Api_rest.json${1:+ + NSwag klient}"
