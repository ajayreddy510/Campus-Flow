#!/usr/bin/env bash
# Builds the Blazor WebAssembly frontend into dist/wwwroot. Vercel has no .NET image, so install the SDK if needed.
set -euo pipefail
cd "$(dirname "$0")/.."

if [ -z "${API_BASE_URL:-}" ]; then
  echo "Set API_BASE_URL to your Render address, for example https://campusflow-api.onrender.com" >&2
  exit 1
fi

if ! command -v dotnet >/dev/null || ! dotnet --list-sdks | grep -q '^10\.'; then
  curl -sSL --fail --retry 3 https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$HOME/.dotnet"
  export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
fi
# The build image may lack the ICU libraries. This affects build tools only, not the site.
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

# Written before publishing so the compressed copies match.
settings=src/CampusFlow.Web/wwwroot/appsettings.json
cp "$settings" /tmp/appsettings.backup
trap 'cp /tmp/appsettings.backup "$settings"' EXIT
printf '{ "ApiBaseUrl": "%s" }\n' "${API_BASE_URL%/}" > "$settings"

rm -rf dist
dotnet publish src/CampusFlow.Web/CampusFlow.Web.csproj -c Release -o dist
