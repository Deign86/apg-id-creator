#!/usr/bin/env bash
# Builds the web version into web/dist. Run by Cloudflare (README.md, "Publishing"), by GitHub and by hand.
set -euo pipefail
cd "$(dirname "$0")"

# The register it opens, as in a release of the desktop apps. Published without one, every number would go unchecked.
if [[ -n "${WORKERS_CI:-}" && ( -z "${IDMAKER_FIREBASE_PROJECT_ID:-}" || -z "${IDMAKER_FIREBASE_API_KEY:-}" ) ]]; then
  echo "IDMAKER_FIREBASE_PROJECT_ID and IDMAKER_FIREBASE_API_KEY are not set, so this would be an ID Maker with no shared register. Nothing was built." >&2
  exit 1
fi

# .NET 10, where the computer has none, as Cloudflare's. That one may lack .NET's language data too, which a build can do without.
if ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
  curl -fsSL --retry 3 https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$HOME/.dotnet"
  export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH" DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
fi
export DOTNET_NOLOGO=true DOTNET_CLI_TELEMETRY_OPTOUT=true

# The portrait model: the same file as the desktop apps', from the one place its address and its hash are written.
vision=../windows/IdMaker.Vision
model=$vision/Models/modnet.onnx
pinned() { sed -n "s:.*<$1>\(.*\)</$1>.*:\1:p" "$vision/IdMaker.Vision.csproj"; }
[[ -f $model ]] || curl -fsSL --retry 3 "$(pinned ModelUrl)" -o "$model"
echo "$(pinned ModelSha256)  $model" | sha256sum --check --quiet

rm -rf dist bin/site
dotnet publish IdMaker.Web -c Release -o bin/site
mv bin/site/wwwroot dist
# Cloudflare packs files by itself.
find dist \( -name '*.br' -o -name '*.gz' \) -delete
cp _headers dist/

# This build's name: in the page, and beside it for a page already open to compare with (wwwroot/js/update.js).
commit="${WORKERS_CI_COMMIT_SHA:-${GITHUB_SHA:-}}"
build="${commit:0:7}"
build="${build:-$(date -u +%Y%m%d%H%M%S)}"
sed -i.bak "s/<meta name=\"build\" content=\"dev\" \/>/<meta name=\"build\" content=\"$build\" \/>/" dist/index.html
rm dist/index.html.bak
grep -q "content=\"$build\"" dist/index.html
echo "{\"build\":\"$build\"}" > dist/version.json
echo "Built $build into web/dist."
