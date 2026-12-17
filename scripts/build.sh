#!/usr/bin/env bash
# Compila e publica o VozBridge para Windows em duas formas:
#   dist/          -> self-contained em pasta (forma planejada; requer nada no Windows)
#   dist-single/   -> self-contained em arquivo único (para máquinas com Smart App Control
#                     ativo, que bloqueia DLL gerenciada não assinada carregada da pasta)
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

if ! command -v dotnet >/dev/null 2>&1; then
  echo "error: dotnet não encontrado. Instale o SDK em \$HOME/.dotnet (ver README)." >&2
  exit 1
fi

echo "dotnet $(dotnet --version)"

# --dev compila com DEVTOOLS (menu "Monitor (dev)…" com memória/CPU em tempo real).
# A build normal (e a do pacote da Store) não recebe o flag e não expõe a janela.
DEV_PROP=()
if [ "${1:-}" = "--dev" ]; then
  DEV_PROP=(-p:DevTools=true)
  echo "modo desenvolvimento: DEVTOOLS ativo"
fi

rm -rf dist dist-single

echo "== publish: pasta (dist/) =="
dotnet publish VozBridge/VozBridge.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  "${DEV_PROP[@]}" \
  -o dist

# Nativas Linux/macOS não servem para o destino Windows.
find dist -maxdepth 1 \( -name '*.so' -o -name '*.dylib' \) -delete

if [ ! -f dist/VozBridge.exe ]; then
  echo "error: dist/VozBridge.exe não foi gerado." >&2
  exit 1
fi

if [ ! -f dist/sherpa-onnx-c-api.dll ] || [ ! -f dist/onnxruntime.dll ]; then
  echo "error: nativas do sherpa-onnx/ONNX Runtime ausentes em dist/." >&2
  exit 1
fi

echo "OK: dist/VozBridge.exe ($(ls -lh dist/VozBridge.exe | awk '{print $5}')), pasta com $(find dist -maxdepth 1 -type f | wc -l) arquivos"

echo "== publish: arquivo único (dist-single/) =="
dotnet publish VozBridge/VozBridge.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  "${DEV_PROP[@]}" \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -o dist-single

find dist-single -maxdepth 1 \( -name '*.so' -o -name '*.dylib' \) -delete

if [ ! -f dist-single/VozBridge.exe ]; then
  echo "error: dist-single/VozBridge.exe não foi gerado." >&2
  exit 1
fi

echo "OK: dist-single/VozBridge.exe ($(ls -lh dist-single/VozBridge.exe | awk '{print $5}'))"
