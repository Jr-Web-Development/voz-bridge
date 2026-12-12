#!/usr/bin/env bash
# Empacota o VozBridge em MSIX para a Microsoft Store.
# Uso: bash scripts/msix.sh [--identity <Name> --publisher <CN=...>]
# Sem Identity/Publisher reais o pacote é gerado, mas a Store recusa o upload.
# Requer: dotnet (WSL) e acesso ao Windows para rodar makeappx (via interop).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export PATH="$DOTNET_ROOT:$PATH"
PS='/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe'

IDENTITY=""; PUBLISHER=""
while [ $# -gt 0 ]; do
  case "$1" in
    --identity) IDENTITY="$2"; shift 2 ;;
    --publisher) PUBLISHER="$2"; shift 2 ;;
    *) echo "arg desconhecido: $1"; exit 2 ;;
  esac
done

WINUSER="$("$PS" -NoProfile -Command '$env:USERNAME' 2>/dev/null | tr -d '\r\n')"
WINHOME="/mnt/c/Users/$WINUSER"
[ -d "$WINHOME" ] || { echo "não encontrei $WINHOME"; exit 1; }

echo "== 1/5 publish (pasta; MSIX não aceita arquivo único)"
rm -rf "$ROOT/dist-msix"
dotnet publish "$ROOT/VozBridge/VozBridge.csproj" -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=false -o "$ROOT/dist-msix" -v minimal | tail -1
rm -f "$ROOT"/dist-msix/*.so

echo "== 2/5 stage (payload + manifesto + assets)"
STAGE="$ROOT/dist-msix-stage"
rm -rf "$STAGE"; mkdir -p "$STAGE/Assets"
# não empacotar o .msix de uma rodada anterior (dobraria o tamanho) nem o .pdb
cp -r "$ROOT/dist-msix/." "$STAGE/"
rm -f "$STAGE"/*.msix "$STAGE"/*.pdb
cp "$ROOT/msix/Package.appxmanifest" "$STAGE/AppxManifest.xml"
cp "$ROOT"/msix/Assets/*.png "$STAGE/Assets/"
if [ -n "$IDENTITY" ] || [ -n "$PUBLISHER" ]; then
  [ -n "$IDENTITY" ] && sed -i "s|Name=\"VozBridge[^\"]*\"|Name=\"$IDENTITY\"|" "$STAGE/AppxManifest.xml"
  [ -n "$PUBLISHER" ] && sed -i "s|Publisher=\"[^\"]*\"|Publisher=\"$PUBLISHER\"|" "$STAGE/AppxManifest.xml"
fi
# versão do pacote vem do csproj (a Store exige incremento a cada envio)
CSPROJ_VERSION="$(grep -oP '(?<=<Version>)[^<]+' "$ROOT/VozBridge/VozBridge.csproj" | head -1)"
if [ -n "$CSPROJ_VERSION" ]; then
  [[ "$CSPROJ_VERSION" != *.*.*.* ]] && CSPROJ_VERSION="${CSPROJ_VERSION}.0"
  # ancora na linha <Identity>: um sed solto em Version="..." também atingiria MinVersion/MaxVersionTested
  sed -i -E "s|(<Identity[^>]*Version=\")[^\"]*\"|\1$CSPROJ_VERSION\"|" "$STAGE/AppxManifest.xml"
  if ! grep -q "<Identity[^>]*Version=\"$CSPROJ_VERSION\"" "$STAGE/AppxManifest.xml"; then
    echo "ERRO: versão $CSPROJ_VERSION não aplicada na Identity"; exit 1
  fi
fi
echo "   identity=${IDENTITY:-<placeholder>} publisher=${PUBLISHER:-<placeholder>} version=${CSPROJ_VERSION:-<manifest>}"

echo "== 3/5 ferramentas (Microsoft.Windows.SDK.BuildTools)"
TOOLS="$ROOT/.msix-tools"
# marcador: pasta completa (makeappx só funciona com as DLLs vizinhas)
if [ ! -f "$TOOLS/Microsoft.Tools.Connectivity.dll" ]; then
  rm -rf "$TOOLS"
  mkdir -p "$TOOLS"
  cat > "$TOOLS/tmp.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultItems>false</EnableDefaultItems></PropertyGroup>
  <ItemGroup><PackageReference Include="Microsoft.Windows.SDK.BuildTools" Version="*" /></ItemGroup>
</Project>
EOF
  (cd "$TOOLS" && dotnet restore tmp.csproj >/dev/null)
  SRC=$(find ~/.nuget/packages/microsoft.windows.sdk.buildtools -type d -name x64 -path "*bin*" | head -1)
  # makeappx precisa da pasta inteira (side-by-side: msvcp140/vcruntime)
  cp -r "$SRC"/. "$TOOLS"/
fi
[ -f "$TOOLS/makeappx.exe" ] || { echo "makeappx não encontrado"; exit 1; }

echo "== 4/5 copiando para o Windows (makeappx não aceita caminho UNC do WSL)"
RUNID="$(date +%s)-$$"
WINTOOLS="$WINHOME/AppData/Local/Temp/vb-makeappx-$RUNID"
WINSTAGE="$WINHOME/AppData/Local/Temp/vb-msix-$RUNID"
# ferramentas: reusar se já houver (Windows pode manter handle aberto e travar o rm)
mkdir -p "$WINTOOLS"
cp -r "$TOOLS"/. "$WINTOOLS"/
rm -rf "$WINSTAGE" || true
mkdir -p "$WINSTAGE"
cp -r "$STAGE"/. "$WINSTAGE"/

echo "== 5/5 pack + validate"
# caminhos NATIVOS do Windows (wslpath -w) — PowerShell não entende /mnt/c/...
WINTOOLS_W="$(wslpath -w "$WINTOOLS")"
WINSTAGE_W="$(wslpath -w "$WINSTAGE")"
TEMPDIR_W="$(wslpath -w "$WINHOME/AppData/Local/Temp")"
# hash do binário recém-publicado: garante que o pacote carrega o CÓDIGO DESTE COMMIT
EXPECTED_DLL="$(sha256sum "$ROOT/dist-msix/VozBridge.dll" | cut -d' ' -f1)"
# versão esperada vem do csproj (<Version>1.0.2</Version> -> 1.0.2.0), para o pacote não sair velho
EXPECTED_VERSION="$(grep -oP '(?<=<Version>)[^<]+' "$ROOT/VozBridge/VozBridge.csproj" | head -1)"
[ -n "$EXPECTED_VERSION" ] && [[ "$EXPECTED_VERSION" != *.*.*.* ]] && EXPECTED_VERSION="${EXPECTED_VERSION}.0"
echo "   versão esperada: ${EXPECTED_VERSION:-<desconhecida>}"

cat > "$WINTOOLS/pack.ps1" <<'PSEOF'
param([string]$Tools, [string]$Stage, [string]$TempDir, [string]$RunId, [string]$ExpectedDll, [string]$ExpectedVersion)
$ErrorActionPreference = "Stop"
$exe = Join-Path $Tools "makeappx.exe"
$out = Join-Path $TempDir "VozBridge-$RunId.msix"
Remove-Item $out -Force -ErrorAction SilentlyContinue
& $exe pack /d $Stage /p $out /o | Select-Object -Last 2
if ($LASTEXITCODE -ne 0) { throw "makeappx pack retornou $LASTEXITCODE" }
if (-not (Test-Path $out)) { throw "makeappx nao gerou o pacote" }
Write-Output ("msix: " + [math]::Round((Get-Item $out).Length/1MB,1) + " MB")
$chk = Join-Path $TempDir "vbcheck-$RunId"
Remove-Item $chk -Recurse -Force -ErrorAction SilentlyContinue
& $exe unpack /p $out /d $chk /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw "unpack retornou $LASTEXITCODE" }
$id = (Select-String -Path (Join-Path $chk "AppxManifest.xml") -Pattern "<Identity").Line.Trim()
if ($id -notmatch "JoseAparecidoRamosJunior\.VozBridge") { throw "identidade inesperada: $id" }
if ($id -notmatch "CN=BE0A87AC-65AD-4265-9C1A-128EE74536A7") { throw "publisher inesperado: $id" }
$esperado = 'Version="' + $ExpectedVersion + '"'
if ($ExpectedVersion -and -not $id.Contains($esperado)) {
  throw "versao do pacote nao confere com o csproj: esperado $ExpectedVersion em $id"
}
Write-Output ("identidade ok: " + $id)
$alvo = (Select-String -Path (Join-Path $chk "AppxManifest.xml") -Pattern "<TargetDeviceFamily").Line
if ($alvo -notmatch 'MinVersion="10\.0\.17763\.0"') {
  throw ("MinVersion corrompido (esperado 10.0.17763.0): " + $alvo.Trim())
}
Write-Output ("alvo ok: " + $alvo.Trim())
$dll = Join-Path $chk "VozBridge.dll"
$got = (Get-FileHash $dll -Algorithm SHA256).Hash
if ($got -ne $ExpectedDll.ToUpper()) { throw "pacote carrega outro binario: $got != $ExpectedDll" }
Write-Output ("conteudo ok: VozBridge.dll " + $got.Substring(0,16) + " (igual ao build atual)")
Write-Output ("arquivos: " + @(Get-ChildItem $chk -Recurse -File).Count)
PSEOF

"$PS" -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w "$WINTOOLS/pack.ps1")" \
  -Tools "$WINTOOLS_W" -Stage "$WINSTAGE_W" -TempDir "$TEMPDIR_W" -RunId "$RUNID" -ExpectedDll "$EXPECTED_DLL" -ExpectedVersion "$EXPECTED_VERSION" 2>&1 | tr -d '\r' | sed 's/^/   /'
cp "$WINHOME/AppData/Local/Temp/VozBridge-$RUNID.msix" "$ROOT/dist-msix/VozBridge.msix"
echo "   pacote: dist-msix/VozBridge.msix ($(du -h "$ROOT/dist-msix/VozBridge.msix" | cut -f1))"
