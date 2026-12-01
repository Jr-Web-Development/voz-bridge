#!/usr/bin/env bash
# Prepara um teste do VozBridge em Windows Sandbox (imagem limpa, sem Smart App Control).
#
# Por que: nesta máquina o Smart App Control bloqueia binário não assinado; a imagem do
# Windows Sandbox não tem essa política, então dá para validar o app ANTES de comprar
# certificado. Microfone é redirecionado pelo host (AudioInput) e o clipboard é compartilhado.
#
# Uso:  bash scripts/sandbox/prepare.sh
# Saída: pasta no Windows com o app + vozbridge.wsb + instruções.
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT_DIR"

SRC="$ROOT_DIR/dist-single"
[ -f "$SRC/VozBridge.exe" ] || SRC="$ROOT_DIR/dist"
if [ ! -f "$SRC/VozBridge.exe" ]; then
  echo "error: rode 'bash scripts/build.sh' antes (dist/ ou dist-single/)." >&2
  exit 1
fi

# Perfil do usuário Windows: detecta sozinho (%USERPROFILE%) e aceita override.
if [ -z "${WINUSER_DIR:-}" ] && [ -n "${WINUSER:-}" ]; then
  WINUSER_DIR="/mnt/c/Users/$WINUSER"
fi
if [ -z "${WINUSER_DIR:-}" ]; then
  # PowerShell do Windows (caminho absoluto: cmd.exe/powershell.exe podem não estar no PATH do WSL)
  _ps="/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe"
  if [ -x "$_ps" ]; then
    _profile="$("$_ps" -NoProfile -Command '$env:USERPROFILE' 2>/dev/null | tr -d '\r' | head -n1)"
  fi
  if [ -z "${_profile:-}" ] && [ -x /mnt/c/Windows/System32/cmd.exe ]; then
    _profile="$(cd /mnt/c && /mnt/c/Windows/System32/cmd.exe /c 'echo %USERPROFILE%' 2>/dev/null | tr -d '\r' | tail -n1)"
  fi
  if [ -n "${_profile:-}" ] && command -v wslpath >/dev/null 2>&1; then
    WINUSER_DIR="$(wslpath -u "$_profile" 2>/dev/null || true)"
  fi
fi
if [ ! -d "${WINUSER_DIR:-}" ]; then
  echo "error: não encontrei o perfil do Windows. Defina WINUSER_DIR=/mnt/c/Users/<usuario>." >&2
  exit 1
fi
DEST="$WINUSER_DIR/AppData/Local/Temp/VozBridge-sandbox"

echo "== copiando $SRC -> $DEST =="
rm -rf "$DEST"
mkdir -p "$DEST"
cp -r "$SRC"/* "$DEST"/

# Caminho Windows do host para o <MappedFolder>
HOST_FOLDER="$(wslpath -w "$DEST")"

cat > "$DEST/vozbridge.wsb" <<XML
<Configuration>
  <VGpu>Disable</VGpu>
  <Networking>Enable</Networking>
  <AudioInput>Enable</AudioInput>
  <ClipboardRedirection>Enable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>${HOST_FOLDER}</HostFolder>
      <SandboxFolder>C:\\VozBridge</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>cmd /c start "" C:\\VozBridge\\VozBridge.exe</Command>
  </LogonCommand>
</Configuration>
XML

printf '\xEF\xBB\xBF' > "$DEST/LEIA-ME.txt"
cat >> "$DEST/LEIA-ME.txt" <<'TXT'
TESTE DO VOZBRIDGE NO WINDOWS SANDBOX
=====================================

1) O app abre sozinho na bandeja (ícone ao lado do relógio).
2) Abra o Notepad dentro do Sandbox: Win+R -> notepad -> Enter.
3) Clique no Notepad, aperte F9, fale uma frase, espere a pausa (~1 s).
   O texto deve aparecer no Notepad, em uma única linha.
4) F9 de novo desliga. Ctrl+Shift+F9 interrompe na hora.
5) Menu da bandeja -> "Testar microfone (3 s)" para ver frames/pico.
   ATENCAO: dentro de VM/RDP o dispositivo de entrada pode nao ser enumerado pelo MME.
   O app cai automaticamente para WASAPI. Se --test-mic disser "nenhum frame" ou
   "não foi possível abrir", isso e limite da sessao remota, NAO do VozBridge:
   nesse caso valide no Sandbox colagem, bandeja, estados e --test-paste, e teste o
   microfone no host depois (ou em outro PC Windows sem SAC).
6) Para testar provedor: menu -> Configurações -> Provedor. A chave vem da variável de
   ambiente do Sandbox (ele não herda as do host): defina antes de F9 num cmd do Sandbox, ex.:
       set OPENROUTER_API_KEY=...
       C:\VozBridge\VozBridge.exe
   Sem chave, F9 mostra "Variável de ambiente ... não definida" (comportamento esperado).

Testes de linha de comando (dentro do Sandbox, num cmd):
   C:\VozBridge\VozBridge.exe --test-no-audio
   C:\VozBridge\VozBridge.exe --test-mic
   C:\VozBridge\VozBridge.exe --test-paste
   C:\VozBridge\VozBridge.exe --test-connection --provider opencode

O Sandbox é descartável: configuração/logs desaparecem ao fechar. Nada é gravado no host.
TXT

echo
echo "== pronto =="
echo "pasta: $DEST"
echo "config: $DEST/vozbridge.wsb"
echo
echo "Pré-requisito (UMA vez, PowerShell como administrador):"
echo '  dism /online /enable-feature /featurename:Containers-DisposableClientVM /all /norestart'
echo "  (reinicie se o Windows pedir; o recurso pode ser desativado depois do mesmo jeito)"
echo
echo "Para testar: abra (duplo clique) $DEST/vozbridge.wsb"
