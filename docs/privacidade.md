# Política de privacidade — VozBridge

Última atualização: 1º de dezembro de 2026.

O VozBridge é um aplicativo de ditado por voz. Esta política descreve, de forma direta, o que o
aplicativo faz com os seus dados.

## O que o aplicativo coleta

Nada é coletado para nós. Não há telemetria, não há analytics, não há conta de usuário e o
aplicativo não envia dados para o desenvolvedor.

## Áudio do microfone

- O áudio é capturado **somente enquanto o ditado está ativo** (tecla `F9` liga e desliga).
- O áudio é mantido **apenas em memória**, durante o ditado.
- **Nenhum áudio é gravado em disco.** O aplicativo não cria arquivos `.wav`, `.pcm` ou similares.
- **Provedor local (padrão):** o reconhecimento acontece inteiramente no seu computador
  (modelo NVIDIA Parakeet TDT executado por sherpa-onnx/ONNX Runtime). O áudio **não sai da máquina**.
- **Provedores em nuvem (opcionais):** se você configurar xAI, OpenRouter, OpenCode, NVIDIA NIM ou um
  endpoint próprio, o áudio da frase é enviado a esse provedor para transcrição, sob a política de
  privacidade dele. Essa escolha é feita e pode ser revertida por você em Configurações → Provedor.

## Texto transcrito

- O texto é usado para uma única finalidade: inserir no campo que estava em foco quando você ativou
  o ditado (área de transferência + `Ctrl+V`, sem Enter).
- O texto **não** é registrado em log. O log guarda apenas tamanho em caracteres e o título da janela.
- Se a janela de destino não estiver em foco, o texto fica em memória na fila de pendências e é
  colado quando você voltar. Essa fila **não** é gravada em disco e não sobrevive ao fechamento do app.

## Configurações e logs

- Configuração: `%APPDATA%\VozBridge\settings.json` (ou o diretório virtualizado do pacote MSIX).
- Logs: `%LOCALAPPDATA%\VozBridge\logs` — contêm eventos técnicos, nunca áudio e nunca o texto ditado.
- Chaves de API informadas **na tela** são guardadas criptografadas com **DPAPI** (escopo do seu
  usuário do Windows) em `%APPDATA%\VozBridge\keys.json`; alternativamente, o aplicativo lê a
  variável de ambiente do provedor. A chave nunca é gravada em log nem em texto puro.

## Área de transferência

O texto é colocado na área de transferência para ser colado. O conteúdo anterior é restaurado
~700 ms depois, quando possível.

## Rede

O aplicativo acessa a rede apenas se você escolher um provedor em nuvem, ou para baixar o modelo
do reconhecedor local na primeira configuração.

## Crianças

O aplicativo não é direcionado a crianças e não coleta dados pessoais de nenhum usuário.

## Contato

Dúvidas: abra uma issue em https://github.com/Jr-Web-Development/voz-bridge/issues
