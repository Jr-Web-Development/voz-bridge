#!/usr/bin/env bash
# Assina os binários do VozBridge com Authenticode + timestamp RFC3161.
#
# Requer: osslsigncode (sudo apt install osslsigncode) e um certificado de assinatura
# de código (.pfx) emitido por CA reconhecida — autoassinado NÃO passa no Smart App
# Control, que exige publisher com reputação (ISG).
#
# Uso:
#   SIGN_PFX=/caminho/vozbridge.pfx SIGN_PFX_PASSWORD='senha' bash scripts/sign.sh
#
# Opcional:
#   SIGN_TS=http://timestamp.digicert.com   (ou outro servidor RFC3161)
#   SIGN_URL=https://exemplo/vozbridge      (página do produto)
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

: "${SIGN_PFX:?defina SIGN_PFX=/caminho/do/certificado.pfx}"
: "${SIGN_PFX_PASSWORD:?defina SIGN_PFX_PASSWORD=...}"
SIGN_TS="${SIGN_TS:-http://timestamp.digicert.com}"
SIGN_URL="${SIGN_URL:-}"

if [ ! -f "$SIGN_PFX" ]; then
  echo "error: $SIGN_PFX não encontrado." >&2
  exit 1
fi

if ! command -v osslsigncode >/dev/null 2>&1; then
  echo "error: osslsigncode ausente. Instale com: sudo apt install osslsigncode" >&2
  exit 1
fi

sign_one() {
  local file="$1"
  [ -f "$file" ] || return 0
  local tmp="${file}.signed"
  osslsigncode sign \
    -pkcs12 "$SIGN_PFX" \
    -pass "$SIGN_PFX_PASSWORD" \
    -n "VozBridge" \
    ${SIGN_URL:+-i "$SIGN_URL"} \
    -h sha256 \
    -ts "$SIGN_TS" \
    -in "$file" \
    -out "$tmp"
  mv -f "$tmp" "$file"
  echo "assinado: $file"
}

# Primeira parte (nosso código). Bibliotecas de terceiros (NAudio, Vosk, runtime .NET)
# não são assinadas com este certificado: assinar o que não é nosso seria falsidade.
sign_one dist/VozBridge.exe
sign_one dist/VozBridge.dll
sign_one dist-single/VozBridge.exe

echo
echo "Verificação (Windows):"
echo "  powershell.exe -NoProfile -Command \"Get-AuthenticodeSignature 'C:\\caminho\\VozBridge.exe' | Format-List Status,SignerCertificate\""
echo "Status esperado: Valid"
echo
echo "Observação: libvosk.dll e as DLLs do runtime continuam sem assinatura; para o Vosk"
echo "ser carregado sob Smart App Control, use um build sem Vosk ou assine as nativas"
echo "com um certificado próprio (não é o caso do pacote de terceiros)."
