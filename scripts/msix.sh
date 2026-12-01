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
dotnet publish "$ROOT/VozBridge/VozBridge.csproj" -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=false -o "$ROOT/dist-msix" -v minimal | tail -1
rm -f "$ROOT"/dist-msix/*.so

echo "== 2/5 stage (payload + manifesto + assets)"
STAGE="$ROOT/dist-msix-stage"
rm -rf "$STAGE"; mkdir -p "$STAGE/Assets"
cp -r "$ROOT/dist-msix/." "$STAGE/"
cp "$ROOT/msix/Package.appxmanifest" "$STAGE/AppxManifest.xml"
cp "$ROOT"/msix/Assets/*.png "$STAGE/Assets/"
if [ -n "$IDENTITY" ] || [ -n "$PUBLISHER" ]; then
  [ -n "$IDENTITY" ] && sed -i "s|Name=\"VozBridge[^\"]*\"|Name=\"$IDENTITY\"|" "$STAGE/AppxManifest.xml"
  [ -n "$PUBLISHER" ] && sed -i "s|Publisher=\"[^\"]*\"|Publisher=\"$PUBLISHER\"|" "$STAGE/AppxManifest.xml"
fi
echo "   identity=${IDENTITY:-<placeholder>} publisher=${PUBLISHER:-<placeholder>}"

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
WINTOOLS="$WINHOME/AppData/Local/Temp/vb-makeappx"
WINSTAGE="$WINHOME/AppData/Local/Temp/vb-msix"
rm -rf "$WINTOOLS" "$WINSTAGE"; mkdir -p "$WINTOOLS" "$WINSTAGE"
cp -r "$TOOLS"/. "$WINTOOLS"/
cp -r "$STAGE"/. "$WINSTAGE"/

echo "== 5/5 pack"
"$PS" -NoProfile -Command "
\$out = \"\$env:TEMP\\VozBridge.msix\"
& \"\$env:TEMP\\vb-makeappx\\makeappx.exe\" pack /d \"\$env:TEMP\\vb-msix\" /p \$out /o | Select-Object -Last 2
if (-not (Test-Path \$out)) { exit 1 }
Write-Output (\"msix ok: \" + [math]::Round((Get-Item \$out).Length/1MB,1) + \" MB\")
" 2>&1 | tr -d '\r' | sed 's/^/   /'
cp "$WINHOME/AppData/Local/Temp/VozBridge.msix" "$ROOT/dist-msix/VozBridge.msix"
echo "   pacote: dist-msix/VozBridge.msix ($(du -h "$ROOT/dist-msix/VozBridge.msix" | cut -f1))"
