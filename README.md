# VozBridge — ditado por voz nativo para Windows

Aplicativo de bandeja (WinForms, .NET 10, `win-x64`) que captura o microfone, transcreve em
português brasileiro e insere o texto no campo que estava focado quando o ditado começou.
A inserção é feita com clipboard + `Ctrl+V` (ou `Ctrl+Shift+V`), **nunca** com Enter, e o app
**não executa comandos**.

Alvo principal: o terminal integrado do herdr, mas qualquer campo que aceite colagem funciona.

- Áudio apenas em memória: nada de `.wav`/`.pcm` em disco.
- Texto final vai para o clipboard e é colado na janela-alvo; se a janela não estiver em foco,
  o texto fica em uma fila em memória e é colado automaticamente quando ela voltar.
- Um único alvo por ditado: `GetForegroundWindow()` no instante em que o ditado liga.

## Requisitos

- Windows 10/11 x64.
- Microfone padrão do sistema (Configurações → Privacidade → Microfone → permitir apps da área
  de trabalho).
- **Nada** de Python, PyTorch, WSL em runtime, Whisper.cpp ou serviços Microsoft.
- Para compilar: SDK .NET 10 no WSL (o build gera o executável Windows; o Windows não precisa de
  runtime porque a publicação é self-contained).

## Compilar (no WSL)

Não existe SDK .NET no Windows nem no WSL por padrão, e sem ele não há compilação. A instalação
é feita sem `sudo` em `~/.dotnet` (~240 MB):

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$HOME/.dotnet"
export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$DOTNET_ROOT:$PATH"
dotnet --version   # 10.0.404 (ou 10.0.4xx)
```

Publicar as duas formas:

```bash
bash scripts/build.sh
```

O script gera:

| Saída | Forma | Quando usar |
|---|---|---|
| `dist/` | self-contained **em pasta** (`VozBridge.exe` + DLLs, `libvosk.dll` incluída) | forma principal |
| `dist-single/` | self-contained **arquivo único** (`VozBridge.exe` ~104 MB) | distribuição em um só arquivo; **não** contorna Smart App Control (ver limitações de verificação) |

Cross-build: o projeto usa `net10.0-windows` + `EnableWindowsTargeting` e targets MSBuild copiam as
nativas `win-x64` do sherpa-onnx/ONNX Runtime quando o build roda no Linux; `scripts/build.sh` remove
as nativas Linux (`*.so`) do resultado.

## Executar no Windows

Copie a pasta (`dist/` ou `dist-single/`) para um caminho local, por exemplo
`C:\Users\<voce>\VozBridge`, e execute `VozBridge.exe` (duplo clique ou pelo menu Iniciar).

Pelo PowerShell, a partir do WSL:

```powershell
# troque <sua-distro> pelo nome da sua (wsl -l -q)
$exe = '\\wsl.localhost\<sua-distro>\home\<usuario>\projetos\voz-bridge\dist-single\VozBridge.exe'

# PowerShell NÃO espera apps de subsistema GUI com "&"; use Start-Process
Start-Process -FilePath $exe -Wait -PassThru | Select-Object ExitCode
```

Ao iniciar, o app fica na bandeja com ícone **cinza** e tooltip `VozBridge — Ditado desativado`.
Segunda instância encerra silenciosamente (mutex `VozBridge.SingleInstance`).

## Instalação local (caminho normal, sem instalador)

Forma direta, sem admin e sem Inno/Store — é o que o usuário final faria:

```powershell
# no Windows, a partir do repositório (ou de uma cópia com dist\ ao lado de scripts\)
powershell -ExecutionPolicy Bypass -File scripts\install-local.ps1
# ou, usando o bundle de arquivo único:
powershell -ExecutionPolicy Bypass -File scripts\install-local.ps1 -SingleFile
# opcionais: atalho na área de trabalho e início automático com o Windows
powershell -ExecutionPolicy Bypass -File scripts\install-local.ps1 -DesktopShortcut -StartWithWindows
```

O script copia `dist\` (ou `dist-single\`) para `%LOCALAPPDATA%\VozBridge\app`, cria atalho no
menu Iniciar (e, se pedido, na área de trabalho e em `Startup`), informa o status da assinatura e
não toca em `%APPDATA%\VozBridge` (configuração do usuário). Abrir = menu Iniciar → **VozBridge**.

Sem o script, o caminho manual é: copiar a pasta `dist\` para qualquer lugar do perfil
(`C:\Users\<voce>\VozBridge`), executar `VozBridge.exe` e criar o atalho com
botão direito → *Enviar para* → *Área de trabalho*.

Em máquina com Smart App Control ativo, **esse caminho normal também é bloqueado** enquanto o
executável não estiver assinado (ver “Assinatura de código e instalação”).

## Primeira execução (instalação limpa)

O padrão é o **Parakeet local** (offline, sem chave) — o modelo de **640 MB** não vem no pacote.
Na primeira execução o app avisa pelo balão (*“modelo do reconhecedor ausente”*) e o download fica
em **Configurações → Provedor → “Baixar modelo Parakeet (640 MB)”** (ou pela linha de comando):

```bash
VozBridge.exe --test-download                    # baixa para %LOCALAPPDATA%\VozBridge\models
VozBridge.exe --test-download --dir D:\modelos   # destino alternativo
```

O download vem do Hugging Face (`csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8`), arquivo por
arquivo, com verificação de tamanho mínimo — download truncado falha em vez de virar modelo quebrado.
Medido: 640 MB em ~40 s.

## Chaves de API

O padrão (Parakeet local) **não usa chave**. Só quem escolher um provedor em nuvem precisa de uma,
e agora há duas formas de informá-la:

1. **Pela tela (recomendado para qualquer usuário):** Configurações → Provedor → *Chave de API
   (neste PC)* → **Salvar chave**. A chave é criptografada com **DPAPI** (`keys.json` em
   `%APPDATA%\VozBridge`, protegida para o seu usuário do Windows) e fica ilegível para outra conta
   da máquina ou em cópia do arquivo. O botão **Remover** apaga.
2. **Variável de ambiente** (como antes): `setx OPENROUTER_API_KEY "..."` e reabrir o terminal.

Ordem de resolução: **chave salva → variável de ambiente → ausente**. A chave nunca é gravada em
log e nunca aparece na tela depois de salva. Verificação embutida:

```bash
VozBridge.exe --test-key          # grava, lê, confere e apaga um valor de teste (DPAPI)
```

### Modelos alternativos offline (medidos)

- **NVIDIA Parakeet TDT 0.6B v3** (`nvidia/parakeet-tdt-0.6b-v3`, CC-BY-4.0): 25 idiomas
  **incluindo pt**, com **pontuação e maiúsculas** automáticas. Conversão ONNX int8 (~640 MB:
  encoder 622 MB + decoder 11 MB + joiner 6 MB + tokens) roda em CPU via **sherpa-onnx**, sem
  Python — é o preset `parakeet` do app (`transport = SherpaLocal`).
  Medido nesta máquina (i7-8565U, 4 threads, WAV pt-BR de 17 s gerado por TTS):
  **carga 7,8 s · decode 2,9 s · RTF 0,17** (≈6× mais rápido que o tempo real) e texto com
  pontuação/maiúsculas. Amostra (referência → saída): `"Teste do Voz Bride, reconhecimento de fala
  em português do Brasil. 2 frase com números 23, 47. Nomes técnicos: Herd, Yazibudit, Vebup,
  Camit."` — nomes próprios erram (o Parakeet não aceita vocabulário), pontuação e números vêm
  certos.
  **Latência medida por tamanho de frase** (mesmo processo, int8, 6 threads, i7-8565U com carga):

  | Áudio | Decode | RTF |
  |---|---|---|
  | 2 s | 0,74 s | 0,37 |
  | 4 s | 1,39 s | 0,35 |
  | 6 s | 2,80 s | 0,47 |
  | 8 s | 4,08 s | 0,51 |
  | 12 s | 4,57 s | 0,38 |
  | 17 s | 5,25 s | 0,31 |

  **EcoQoS/prioridade — A/B isolado no mesmo processo (4 decodes de 17,1 s):** sem tuning 3,69 e
  4,52 s (média 4,11 s); com `AboveNormal` + power throttling desligado 3,86 e 3,70 s (média
  3,78 s). Ganho real de **~8%** — o grosso da melhora veio de cortar o silêncio da cauda e de
  decodificar blocos curtos, não do tuning.

  **Delay fala → texto medido no app (build com trim de silêncio, warmup e EcoQoS desligado):**
  0,68–0,92 s para blocos curtos (inclui 600 ms de endpointing; decode de 0,08–0,32 s) e ~1,5 s para
  uma frase de 4 s sem pausa. O log grava por frase: `Delay fala->texto: 747 ms (áudio 1250 ms)`.

  **Chunking piora:** os mesmos 17,1 s decodificados inteiros levam 3,92 s; em blocos de 10 s + 7 s
  levam **8,16 s** e o texto sai corrompido (“23, 45. 7.” em vez de “23, 47”). O transducer offline
  tem custo fixo por chamada, então cortar áudio multiplica o custo. Streaming só existe para
  modelos **em inglês** (`parakeet-unified-en-0.6b-int8-streaming-240/560/1120ms`), e GGML é do
  whisper.cpp (não roda Parakeet); CoreML é macOS.

  **Precisão mista (`run.sh` oficial: encoder int8 + decoder/joiner fp32) — testado, sem ganho:**
  mesmo áudio de 17,1 s, int8 completo deu decode 4,12 s (RTF 0,241) contra 5,17 s (RTF 0,303) do
  misto, com texto equivalente (só trocou “2a frase” por “Segunda frase” e errou os mesmos nomes).
  A mistura é variante de teste do repositório oficial, não padrão: ficamos no **int8 completo**
  (menor e mais rápido).

  **`bpe.vocab` não é publicado** para o v3 (404 nos repositórios `-int8`, fp32 e no modelo da
  NVIDIA). O script oficial de export gera esse arquivo com NeMo/Python, então hotwords no
  Parakeet ficam como **limite conhecido**, não como plano — no app, personalização offline é a
  aba Correções.

  **Vocabulário (hotwords) no Parakeet — medido, não ajuda hoje:** o binding C# expõe
  `HotwordsFile`/`HotwordsScore` e `ModelingUnit`/`BpeVocab` (confirmado por reflexão), mas exige
  `decoding_method = modified_beam_search`. A/B com o mesmo WAV pt-BR e uma lista com
  `herdr/EasyBudget/webhook/commit/VozBridge/Parakeet`, scores 2, 4 e 8, com e sem `bpe`:
  **texto idêntico** (`Erd, e Azibudit, Vebup, Camit`) e custo de RTF 0,21 → 0,26–0,48. Por isso o
  app usa `greedy_search` sem hotwords; personalização hoje é só a aba **Correções**.
  **Requisito crítico:** o processo precisa carregar `onnxruntime.dll` **do próprio app** antes de
  criar o recognizer (`SherpaLocalProvider.PreloadOnnxRuntime`). Sem isso o Windows carrega a ORT
  1.17.1 do `System32` (componente do Windows ML) e o sherpa 2.0.3 (API 28) mata o processo com
  `0xC0000005` — foi o que acontecia com o CLI oficial. Por isso a publicação em **arquivo único
  mantém `onnxruntime.dll` e `sherpa-onnx-c-api.dll` ao lado do exe**.
- **whisper.cpp**: não usa ONNX Runtime, mas neste CPU fica na ordem de 1–2× o tempo real e a via
  CLI exige WAV em disco; com o Parakeet medido a RTF 0,17 ele deixou de ser necessário.

### Segmentação de fala: Silero VAD (padrão) vs RMS

O corte que encerra a frase é o maior pedaço fixo do delay. Com RMS (nível de volume) o
endpointing não pode descer: medido no mesmo áudio, 400 ms cortou no meio da palavra
("Voz Brid", "Nilmaros"). O Silero VAD (modelo de 630 KB em
`%LOCALAPPDATA%\VozBridge\models\silero-vad\silero_vad.onnx`) decide por probabilidade de fala,
então o padrão é **VAD ligado com 300 ms**.

| Mesmo WAV curto (4,2 s), 3 execuções | Mediana |
|---|---|
| RMS, endpointing 600 ms | 1,69 s |
| Silero VAD, endpointing 400 ms | 1,45 s |

Em áudio longo o ganho varia mais (1,8 a 2,9 s entre execuções), então não use esse número
como promessa. O que é estável: RMS @400 **mutila palavra**; VAD não.

### Medição com voz real (herdr, pt-BR, i7-8565U)

> **O que o número mede:** `Delay fala->texto` conta do **último quadro com fala detectada** até o
> texto pronto — ou seja, endpointing + inferência. Não inclui o tempo em que você ficou falando.
> Então "0,91 s" é a espera **depois** da última palavra, não o tempo total desde o início da frase.
> As colunas somam: pausa final + decode + inserção.

> **Ressalva de origem:** estas medições foram feitas com a segmentação **RMS** (antes de o VAD
> chegar ao fluxo do F9). O A/B abaixo, com VAD, é do harness. Repetir com VAD no F9 é o próximo
> número a coletar.

Log do app durante ditado normal (`Delay fala->texto` + `etapa de inserção`):

| Áudio | Fala→texto | Inserção | Total sentido |
|---|---|---|---|
| 0,85 s | 658 ms | 252 ms | **0,91 s** |
| 2,55 s | 914 ms | 10 ms | **0,92 s** |
| 2,65 s | 1178 ms | 7 ms | **1,19 s** |
| 3,20 s | 984 ms | — | ~1,0 s |
| 6,65 s | 1967 ms | — | ~2,0 s |

A parcela fixa é o endpointing (250–300 ms com VAD); o resto cresce ~0,15 s por segundo de
áudio decodificado. A inserção em si custa ~10 ms quando o alvo está em foco (o pico de 252 ms
foi a primeira colagem, com o clipboard ainda frio).

Ajustes em Configurações → Geral: `Segmentação` (liga/desliga o VAD) e `Limiar do Silero VAD`.
Limiar mais baixo (0,30) faz o VAD quebrar frases em pausas curtas — devolve pontuação e
maiúsculas de início de oração; mais alto (0,50) funde frases e o texto sai sem ponto final.
Padrão do app: VAD 0,30 com 300 ms. O piso do campo é **250 ms** (era 300 antes de o VAD existir):
250 só é seguro com o VAD ligado, porque o corte acontece em silêncio real, não em volume baixo. O harness compara configurações sem depender da sua voz:

```bash
VozBridge.exe --test-decode --provider parakeet --wav frase.wav --rms --endpointing 600
VozBridge.exe --test-decode --provider parakeet --wav frase.wav --vad --endpointing 400
VozBridge.exe --test-decode --provider parakeet --wav frase.wav --vad --endpointing 250 --vad-threshold 0.3
```

Cada linha do resultado traz `[N] +X s desde a última fala: texto`, e o app loga
`Delay fala->texto` (provider) + `etapa de inserção` (clipboard/colagem) para fechar o tempo
ponta a ponta.

### Windows Speech (motor do Win+H) — testado e descartado

O provider WinRT (`Windows.Media.SpeechRecognition`) foi implementado, medido e **removido**. O que
funcionou: consentimento de fala aceito e restrição de ditado compilada destravaram o
`ContinuousRecognitionSession.StartAsync` (sem isso o erro vem mascarado, `0x80131501`). O que não
compensou: a sessão contínua **encerra sozinha** por timeout e, no uso real, não entregou texto
melhor que o Parakeet — mantê-lo custaria um TFM com projeções WinRT, consentimento de fala
(áudio pode ir para a Microsoft) e um caminho de captura paralelo ao nosso, sem ganho medido.
Detalhe de plataforma: em app Win32 **não empacotado** o motor pode iniciar e não produzir
resultados. Código do provider removido; `net10.0-windows` restaurado.

### O app aprende o meu jeito de falar?

**Não aprende acusticamente.** Nenhum modelo é treinado ou ajustado: o Parakeet local é estático (não
existe adaptação online) e os provedores de nuvem também não guardam seu áudio para treino. O que
existe — e funciona — são dois mecanismos explícitos:

| Mecanismo | Vale para | Efeito |
|---|---|---|
| **Correções** (`De` → `Para`) | todos os provedores | reescreve erros recorrentes após a transcrição, palavra inteira, case-insensitive |
| **Vocabulário** | provedores batch (`prompt`) | envia os termos como dica ANTES da transcrição |
| Vocabulário no **Parakeet local** | — | **não muda o reconhecimento**; só evita que o termo volte à lista de revisão |

Exemplo real (erros medidos nos testes com o Parakeet, já cadastrados nesta instalação):
`Voz Bride/Vós-Bride/vozbride → VozBridge`, `Erd/Erdra → herdr`, `Azibudit/Yazibudit → EasyBudget`,
`Vebup/Vebok/Veboq/Vibok → webhook`, `Camit/Kamid/Kamita → commit`, `Nilmaros/Nómarus → números`.
São regras de palavra inteira: `Erdogan`, `vebupzinho` e `Camitinho` **não** são alterados (verificado).

> **Pacote automático x regras manuais:** o checkbox *Aplicar pacote técnico automático* cobre só a
> lista embutida (`kamit/camita/comit → commit`, `Vebop/VBOP → webhook`, `herder → herdr`, `Jithab →
> GitHub`, `diploid → deploy`, `yaze budget → EasyBudget`…). Casos como `Erd → herdr` são **regras
> suas**, editáveis na grade; ao clicar *Adicionar pacote de termos técnicos* o automático é desligado
> e a grade passa a valer sozinha.

Exemplo prático: se o modelo escreve sempre “céu” quando você diz “seu” em uma frase técnica,
cadastre `céu → seu` em Correções; se aparecem nomes próprios errados, cadastre-os no Vocabulário
(em provedor de nuvem) e a taxa de acerto sobe.

## Testes embutidos

Todos os modos são do próprio executável e devolvem `0` = PASS, `1` = FAIL, `2` = SKIP
(credencial/modelo ausente). Cada execução grava `%LOCALAPPDATA%\VozBridge\logs\test-<modo>.log`,
sem transcrição e sem chave.

```powershell
$exe = 'C:\caminho\para\VozBridge.exe'

# provedor (com --provider xai|opencode|openrouter|nvidia|vosk|custom; padrão = provider salvo)
Start-Process -FilePath $exe -ArgumentList '--test-connection','--provider','xai' -NoNewWindow -Wait -PassThru |
  Select-Object ExitCode

Start-Process -FilePath $exe -ArgumentList '--test-mic'        -NoNewWindow -Wait -PassThru | Select-Object ExitCode
Start-Process -FilePath $exe -ArgumentList '--test-paste'      -NoNewWindow -Wait -PassThru | Select-Object ExitCode
Start-Process -FilePath $exe -ArgumentList '--test-no-audio'   -NoNewWindow -Wait -PassThru | Select-Object ExitCode
Start-Process -FilePath $exe -ArgumentList '--help'            -NoNewWindow -Wait -PassThru | Select-Object ExitCode
```

Saídas esperadas:

- `--test-connection`: mostra `provider`, `transport`, `endpoint`, `model` e
  `keyEnv=NOME=SET|UNSET` (nunca o valor). Batch envia um WAV de 1 s de silêncio em memória →
  `PASS` em 2xx. Parakeet carrega o modelo e processa 0,5 s de silêncio → `PASS`. Sem chave:
  `API alcançável, credencial ausente` + exit `2`.
- `--test-mic`: 3 s de captura, RMS/pico a cada 500 ms; `PASS` se o dispositivo abriu e chegaram
  frames; aviso `silêncio — fale algo` quando o pico < 100.
- `--test-paste`: espera 5 s (`Foque a janela de destino`), grava
  `Teste VozBridge: ação, coração, ção! 123.` no clipboard, envia o chord configurado (sem Enter),
  imprime os títulos do foreground antes/depois e `PASS` se o clipboard foi definido e o foco não
  mudou. **Confirme visualmente** que o texto apareceu e que nenhuma linha nova foi criada.
- `--test-no-audio`: varre `%LOCALAPPDATA%\VozBridge`, a pasta do executável e
  `%TEMP%\VozBridge` por `.wav .pcm .raw .mp3 .ogg .opus .flac .m4a .webm`; `PASS` se nenhum
  existir.

## Prova de que nenhum áudio vai para o disco

- `MicrophoneCapture` copia cada frame para `byte[]` e entrega por evento; nenhum `FileStream`,
  `File.WriteAllBytes` ou `File.Create` no caminho de áudio.
- `WavEncoder.ToWav` monta o header RIFF **em memória**; `MultipartWriter` monta o corpo
  `multipart/form-data` em um `MemoryStream` (parte `file` com `audio.wav`) e o envia como
  `ByteArrayContent`.
- Logs (`%LOCALAPPDATA%\VozBridge\logs`) e configuração (`%APPDATA%\VozBridge\settings.json`)
  são texto; nenhum é escrito com áudio ou transcrição.
- Verificação automatizada: `--test-no-audio` (exit `0`).

## Troubleshooting

| Sintoma | Causa / solução |
|---|---|
| `0x800711C7` ao iniciar (pasta **ou** arquivo único) | Smart App Control / Code Integrity bloqueia binário não assinado; não há contorno de empacotamento (single-file também é bloqueado) — assine o executável ou rode em máquina com SAC desativado |
| Balão `Não foi possível registrar o atalho F9: já está em uso.` | Outro app usa a combinação; troque em Configurações → Geral |
| `microfone não entregou áudio` | Windows → Privacidade → Microfone → permitir apps da área de trabalho |
| `Credencial inválida ou ausente (401/403)` | Variável de ambiente não definida/errada para o provider ativo |
| Texto não aparece no terminal | Terminal intercepta `Ctrl+V`; salve `Ctrl+Shift+V` em Configurações → Geral |
| Texto não aparece em app elevado | UIPI: rode o VozBridge com o mesmo nível de integridade do destino |
| `Texto aguardando inserção` | A janela-alvo perdeu o foco; volte para ela (colagem automática) ou use o menu |
| Clipboard travado por outro app | O app tenta 5× de 40 ms; se falhar, o texto vai para a fila |
| `settings.json` corrompido | O arquivo é renomeado para `settings.bad-<timestamp>.json` e os padrões são usados |

## Limitações de verificação deste ambiente

Esta máquina de desenvolvimento tem **Smart App Control ativo**
(`HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy\VerifiedAndReputablePolicyState = 1`) e ele
bloqueia binários não assinados na criação do processo e no carregamento de assemblies:

```
Microsoft-Windows-CodeIntegrity/Operational  id 3077/3033
Policy ID: {0283ac0f-fff1-49ae-ada1-8a933130cad6}
Erro: 0x800711C7 ("Uma política de Controle de Aplicativo bloqueou este arquivo")
```

Isso ocorre tanto com `dist/` (pasta) quanto com `dist-single/` (arquivo único); remover a
Marca-da-Web não muda nada (o arquivo só tem o stream `:$DATA`). Consequência prática:

| Item | Situação neste ambiente |
|---|---|
| SDK 10.0.404, build e publicações (`dist/`, `dist-single/`) | **verificado** |
| `--test-no-audio` | **verificado** (PASS, exit 0) |
| `--test-connection --provider xai` | **SKIP** (exit 2): endpoint alcançável, `XAI_API_KEY` ausente |
| `--test-connection --provider opencode` | **SKIP** (exit 2): HTTP 401 sem chave |
| `--test-connection --provider openrouter` | formato multipart corrigido e revalidado; resposta final 403 por limite da própria chave (`$0.00 de $0.00`) |
| `--test-connection --provider nvidia` | HTTP 403 “Authorization failed” (o mesmo com `curl`; credencial/endpoint, não o app) |
| Janela fixa (padrão): destino = janela do F9; microfone não fecha ao trocar de janela | implementado |
| `--test-mic`, `--test-paste`, smoke da bandeja/F9/herdr | **bloqueado**: exigem executar o binário no Windows |
| Fallback WASAPI do microfone | **só compilação**: caminho usado quando o MME não enumera; não executado aqui |

Para validar os itens bloqueados sem comprar certificado, use o **Windows Sandbox** (imagem limpa,
sem Smart App Control), com microfone redirecionado e clipboard compartilhado:

```bash
bash scripts/sandbox/prepare.sh     # copia o app para %TEMP%\VozBridge-sandbox e gera vozbridge.wsb
```

Pré-requisito (uma vez, PowerShell **como administrador**; recurso reversível):

```powershell
dism /online /enable-feature /featurename:Containers-DisposableClientVM /all /norestart
```

Depois abra `%TEMP%\VozBridge-sandbox\vozbridge.wsb`: o app sobe na bandeja dentro do Sandbox,
abra o Notepad e teste F9/fala/colagem.

No Sandbox/RDP o microfone pode não ser enumerado (MME costuma ficar sem dispositivo; o app cai
para WASAPI automaticamente e `--test-mic` mostra o inventário e o backend usado). Se a captura
não abrir ali, é limite da sessão remota: valide colagem/bandeja/estados com `--test-paste` e
teste o microfone no host ou em outro PC. O Sandbox é descartável (configuração e logs não voltam
ao host) e as chaves de API não são herdadas — defina-as num `cmd` de dentro do Sandbox.
Alternativa equivalente: rodar `dist/` numa máquina Windows sem SAC, ou assinar com certificado de
CA com reputação reconhecida (autoassinado não resolve).

## Contribuindo

Contribuições são bem-vindas: abra uma issue descrevendo o caso (provedor, idioma, atalho, erro) ou
um pull request pequeno e focado. O que mais ajuda hoje:

- **Novos provedores** de STT que falem OpenAI-compatible (`/audio/transcriptions`) — já existe base
  em `Stt/OpenAiBatchProvider.cs` e `Config/ProviderPresets.cs`.
- **Correções e termos em português** que melhoram o dia a dia (`Correções`/`Vocabulário` na UI).
- **Testes de runtime**: relatos de latência/precisão com modelo + máquina + áudio.

Para monitorar recursos em tempo real, compile com `bash scripts/build.sh --dev`: aparece o item
**Monitor (dev)…** no menu da bandeja (RAM atual/pico/privada, heap e alocação gerenciada, GC, %CPU,
threads, handles e estado do ditado). Essa janela depende do símbolo `DEVTOOLS` e **não existe** na
build publicada na Store (`scripts/msix.sh` não passa o flag).

Antes do PR: `bash scripts/build.sh` precisa terminar sem erro e os modos de teste
(`--test-connection`, `--test-mic`, `--test-no-audio`) devem continuar passando. O projeto é
Windows/WSL-only (WinForms + P/Invoke), licenciado em MIT.

## Privacidade

- Áudio existe apenas em memória e é enviado ao provedor configurado (ou processado localmente pelo
  Parakeet). Nenhum áudio é gravado, versionado ou enviado a outro destino.
- A fila de textos pendentes é apenas em memória; ao sair, o app pergunta antes de descartar.
- Chave informada na tela fica em `%APPDATA%\VozBridge\keys.json`, criptografada com **DPAPI**
  (escopo do usuário do Windows); alternativamente o app lê a variável de ambiente do provedor.
  A chave nunca aparece em log — apenas `SET`/`UNSET`.
- Nenhum Enter é enviado e nenhum comando é executado — só clipboard + `Ctrl+V`.

## Estrutura

```
VozBridge/
  Assets/VozBridge.ico        ícone do executável (16–256 px, gerado a partir do logo)
  Program.cs                  entrada: modos de teste, mutex, Application.Run
  App/                        estado do ditado, alvo, fila, bandeja, dispatcher de UI
  Audio/MicrophoneCapture.cs  MME (WaveInEvent) 16 kHz/16-bit/mono com fallback WASAPI
  Config/                     settings.json, presets, normalização de texto
  Input/                      P/Invoke, atalhos globais, watcher de foreground
  Insertion/                  clipboard + Ctrl+V, fila de pendentes
  Stt/                        Parakeet local (sherpa-onnx), batch OpenAI-compatível, WAV em memória
  Ui/                         ícone de status, formulário de configurações
scripts/build.sh              publica dist/ (pasta) e dist-single/ (arquivo único)
scripts/sandbox/prepare.sh    prepara teste em Windows Sandbox (sem SAC, mic + clipboard)
scripts/install-local.ps1     copia para %LOCALAPPDATA%, cria atalhos (sem admin, sem instalador)
scripts/sign.sh               assina os binários (osslsigncode + .pfx de CA, RFC3161)
installer/VozBridge.iss       instalador Inno Setup 6 (atalhos, autostart, desinstalador; não compilado aqui)
```
