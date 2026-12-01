# VozBridge — ditado por voz nativo para Windows

Aplicativo de bandeja (WinForms, .NET 10, `win-x64`) que captura o microfone, transcreve em
português brasileiro e insere o texto no campo que estava focado quando o ditado começou.
A inserção é feita com clipboard + `Ctrl+V` (ou `Ctrl+Shift+V`), **nunca** com Enter, e o app
**não executa comandos**.

Alvo principal: o terminal integrado do Herdr, mas qualquer campo que aceite colagem funciona.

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

Cross-build: o projeto usa `net10.0-windows` + `EnableWindowsTargeting` e um target MSBuild copia
as nativas `win-x64` do Vosk quando o build roda no Linux; `scripts/build.sh` remove as nativas
Linux (`*.so`) do resultado.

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

As chaves nunca são gravadas: o app lê a variável de ambiente configurada em cada preset
(`XAI_API_KEY`, `OPENCODE_API_KEY`, `OPENROUTER_API_KEY`, `NVIDIA_API_KEY`, `LOCAL_STT_API_KEY`).

No Windows (permanente para o usuário atual):

```powershell
setx XAI_API_KEY "sua-chave"
# feche e reabra o terminal/bandeja para herdar a variável
```

Do WSL para um processo Windows, use `WSLENV` (sem `setx`):

```bash
export WSLENV="OPENROUTER_API_KEY"
powershell.exe -NoProfile -Command '$env:OPENROUTER_API_KEY.Length'
```

A variável ausente não impede o app de iniciar: o erro aparece no primeiro `F9`, com o nome da
variável no balão. Vosk local não usa chave.

## Microsoft Store (MSIX)

O app é Win32/WinForms, então vai para a Store como **pacote MSIX (Desktop Bridge)** com a
capacidade `runFullTrust`. O manifesto e os ícones ficam em `msix/` e o empacotamento é um script:

```bash
bash scripts/msix.sh                       # placeholders de Identity/Publisher
bash scripts/msix.sh --identity "12345ABCD.VozBridge" --publisher "CN=1234ABCD-..."
```

O script publica em pasta (arquivo único não é aceito), monta o *stage* (payload + `AppxManifest.xml`
+ `Assets/`), baixa o `makeappx` do pacote NuGet `Microsoft.Windows.SDK.BuildTools` e gera
`dist-msix/VozBridge.msix` (~67 MB). O `makeappx` roda no lado Windows do WSL, porque não aceita
caminho UNC.

**O que só você pode fazer** (conta individual, gratuita, editor = seu nome):

1. `storedeveloper.microsoft.com` → conta **Individual** (documento + selfie).
2. Partner Center → reservar o nome **VozBridge** → copiar **Identity Name** e **Publisher (CN=...)**
   e passar no `--identity`/`--publisher`.
3. Preencher a listagem (descrição, capturas, URL de privacidade, suporte) e enviar o `.msix`.

Diferenças no pacote: `%APPDATA%`/`%LOCALAPPDATA%` são virtualizados (`Packages\<id>\...`), o
autostart passa a ser **StartupTask** (desligado por padrão; liga em Configurações → Inicialização) e
o modelo do Parakeet deve ser baixado no primeiro uso, não embutido no pacote.

## Assinatura de código e instalação

O executável é publicado **sem assinatura**. Em Windows com Smart App Control ativo isso basta
para o binário ser bloqueado (`0x800711C7`), como registrado em “Limitações de verificação”.

Tentativa medida com certificado **autoassinado**: `Set-AuthenticodeSignature` aplica a assinatura,
mas `Get-AuthenticodeSignature` devolve `UnknownError` (cadeia termina em raiz não confiável) e
confiar essa raiz no repositório do usuário dispara o “Aviso de Segurança” do Windows — e mesmo
assim o Smart App Control exige publisher com reputação. **Autoassinado não resolve.**

Caminho recomendado (assinatura real):

1. Certificado de assinatura de código de uma CA (OV; EV é o que o SAC aceita de imediato).
2. Assinar os binários publicados a partir do WSL:

   ```bash
   sudo apt install osslsigncode
   SIGN_PFX=/caminho/vozbridge.pfx SIGN_PFX_PASSWORD='senha' bash scripts/sign.sh
   ```

   O script assina `dist/VozBridge.exe`, `dist/VozBridge.dll` e `dist-single/VozBridge.exe` com
   SHA-256 e timestamp RFC3161.
3. Conferir no Windows:

   ```powershell
   Get-AuthenticodeSignature 'C:\caminho\VozBridge.exe' | Format-List Status,SignerCertificate
   # Status esperado: Valid
   ```

4. Nativas de terceiros (`libvosk.dll` e o runtime .NET) continuam sem assinatura nossa — se o
   Vosk precisar rodar sob SAC, isso é um limite do pacote de terceiros, não do VozBridge.

Instalador (Inno Setup 6+, opcional) — **script pronto, não compilado neste ambiente**:

```powershell
iscc installer\VozBridge.iss    # usa dist\ como payload e gera installer\Output\VozBridge-Setup-1.0.0.exe
```

O Inno Setup não está instalado aqui (a instalação exige admin/UAC), então o `.iss` não foi
executado nesta máquina; trate-o como configuração a validar no primeiro build do instalador.
Ele declara `AppMutex=VozBridge.SingleInstance` (mesmo mutex de `Program.cs`), porque o app é só
de bandeja e sem janela principal: sem isso um upgrade com o VozBridge aberto falharia ao
substituir arquivos. Cria atalhos no menu Iniciar/área de trabalho, opção de iniciar com o
Windows e desinstalador; configuração (`%APPDATA%`) e logs (`%LOCALAPPDATA%`) não são apagados
na desinstalação. O instalador também precisa de assinatura para passar no SAC.

Alternativa sem comprar certificado: publicar na **Microsoft Store** (conta individual gratuita),
que reassina o pacote com certificado Microsoft — exige empacotamento MSIX e a conta do usuário.

## Uso

1. Foque a janela de destino (ex.: terminal do Herdr).
2. `F9` liga o ditado — ícone verde, `Ditado ativo`. O áudio começa a ir para o provedor.
3. Fale. Cada pausa de `endpointingMs` (padrão 300 ms com Silero VAD; mínimo 250, máximo 1500) encerra uma frase e o texto é inserido.
4. `F9` desliga (faz flush do que falta e encerra a sessão).
5. `Ctrl+Shift+F9` (fixo) interrompe imediatamente e mantém a fila: `Ditado interrompido (emergência).`

Menu da bandeja:

- status atual (item desabilitado);
- `Ativar/Desativar ditado (F9)`;
- `Colar pendente na janela ativa (N)`;
- `Limpar fila (N)`;
- `Configurações…` (abas Geral, Provedor, Vocabulário, Correções);
- `Testar microfone (3 s)`;
- `Sair` (se houver fila, pergunta `Há N textos pendentes. Sair e descartar?`).

Status exibidos, em ordem de prioridade:
`Erro de conexão` > `Texto aguardando inserção` (fila > 0) > `Conectando…` > `Ditado ativo` >
`Ditado desativado`.

Se a janela-alvo perde o foco antes do texto ficar pronto, o app enfileira e avisa
`Texto aguardando inserção: a janela de destino não está ativa (N bloco(s)).`; ao voltar o foco,
a colagem é automática.

## Providers

| Preset | Transporte | Endpoint padrão | Modelo padrão | Chave |
|---|---|---|---|---|
| `xai` | streaming WebSocket | `wss://api.x.ai/v1/stt` | `grok-voice-transcribe-2.0` | `XAI_API_KEY` |
| `opencode` | batch OpenAI-compatível | `https://opencode.ai/inference/openai/v1` | `grok-voice-transcribe-2.0` | `OPENCODE_API_KEY` |
| `openrouter` | batch OpenAI-compatível | `https://openrouter.ai/api/v1` | `x-ai/grok-stt-2.0` | `OPENROUTER_API_KEY` |
| `nvidia` | batch (NVCF) | `https://2b940e91-a70e-4483-a958-d50408b96589.invocation.api.nvcf.nvidia.com` | (do host) | `NVIDIA_API_KEY` |
| `vosk` | local offline | — | `vosk-model-small-pt-0.3` (32 MB) | — |
| `custom` | batch OpenAI-compatível | `http://127.0.0.1:8000/v1` | — | `LOCAL_STT_API_KEY` |

Limitações conhecidas:

- **xAI (padrão)**: streaming, menor latência; envia `model`, `encoding=pcm`, `sample_rate=16000`,
  `language`, `interim_results=false`, `endpointing`, `format=true` e um `keyterm` por termo do
  vocabulário (máx. 100 termos, 50 caracteres cada). Emite texto só quando
  `is_final && speech_final`; `is_final` sem `speech_final` é ignorado para não duplicar.
  Queda de conexão: backoff 1, 2, 5, 10, 30 s, sem reenviar áudio antigo; 401/403 é fatal.
- **OpenCode Zen**: rota de transcrição confirmada com credencial real:
  `POST https://opencode.ai/inference/openai/v1/audio/transcriptions` aceita
  `model=grok-voice-transcribe-2.0` (sem chave → **401**; com chave válida → **402**). O 402 vem com
  o texto oficial: *“Insufficient balance. This request is pay-as-you-go, billed to OpenCode Models
  credits… OpenCode Go covers only requests to the OpenCode Go provider.”* Ou seja: o plano **Go
  não inclui transcrição** (só chat/decision/embedding) — é preciso crédito pay-as-you-go. O preset
  está correto; o que falta é saldo.
- **OpenRouter**: `POST /api/v1/audio/transcriptions` com multipart (`file`, `model`, `language`,
  `prompt`); emite prompt com o vocabulário. Modelos de transcrição confirmados na API
  (`/api/v1/models/{id}/endpoints`, `modality = audio->transcription`):

  Lista completa do catálogo de transcrição (`GET /api/v1/models?output_modalities=transcription`
  devolve exatamente estes 30 ids, e **todos os 30 foram aceitos pela rota real**
  `/audio/transcriptions` — id inválido responde 400 “does not exist”, id válido responde 403/402 de
  crédito). O botão `Listar…` usa esse filtro, mas só quando ele de fato reduz o catálogo: há
  provedores que **ignoram** o parâmetro e devolvem tudo com 200 (OpenCode: 110 com e sem filtro) —
  nesse caso o app cai para a heurística de nome e não oferece LLM de chat como STT.

  | Modelo | Provedor | `pricing.prompt` (bruto) |
  |---|---|---|
  | `x-ai/grok-stt-2.0` (padrão do preset) | xAI | 0,0000278 |
  | `x-ai/grok-stt-1.0` | xAI | — |
  | `openai/gpt-transcribe` | OpenAI | 0,000075 |
  | `openai/gpt-4o-transcribe` | OpenAI | 0,0000025 |
  | `openai/gpt-4o-mini-transcribe` | OpenAI | 0,00000125 |
  | `openai/whisper-1` | OpenAI | 0,0001 |
  | `openai/whisper-large-v3` | DeepInfra | 0,0000075 |
  | `openai/whisper-large-v3-turbo` | — | 0,00000333 |
  | `nvidia/nemotron-3.5-transcribe` | Morph/PrimeIntellect | 0,0000167 |
  | `nvidia/nemotron-3.5-asr-streaming-multilingual-0.6b` | NVIDIA | 0,000003325 |
  | `nvidia/parakeet-tdt-0.6b-v3` | NVIDIA | 0,0000167 |
  | `moondream/parakeet-ultra` | Moondream | 0,0000167 |
  | `deepgram/nova-3` | Deepgram | 0,0000717 |
  | `assemblyai/universal-3-5-pro` / `3-6-pro` | AssemblyAI | 0,0000833 |
  | `elevenlabs/scribe-v2` / `scribe-v2-medical` | ElevenLabs | 0,0000611 |
  | `google/chirp-3` | Google | 0,0002667 |
  | `google/gemini-3.5-transcribe` | Google | 0,000002 |
  | `mistralai/voxtral-mini-transcribe` / `-3-0` | Mistral | 0,00005 / 0,0000583 |
  | `mistralai/voxtral-small-transcribe-3-0` | Mistral | 0,0000667 |
  | `mistralai/voxtral-mini-3b-2507` / `small-24b-2507-stt` | Mistral | 0,0000167 / 0,00005 |
  | `qwen/qwen3-asr-0.6b` / `1.7b` | Qwen | 0,00000333 / 0,0000075 |
  | `meta/muse-voice-transcribe-1.0` | Meta | 0,00005 |
  | `fish-audio/transcribe-1` / `-1-pro` | Fish Audio | 0,0001 |
  | `microsoft/mai-transcribe-1.5` / `2` | Microsoft AI | 0,36 / 0,1 (unidade diferente — confira) |

  **Preço real medido (não use `pricing.prompt` como US$/s).** Cada resposta de transcrição do
  OpenRouter traz `usage.cost`; medindo com o mesmo áudio de 17,1 s e o mesmo prompt, o custo real
  foi **5 a 20× maior** que `pricing.prompt × 3600`:

  | Modelo | `pricing.prompt`×3600 | **custo real (usage.cost)** | Latência |
  |---|---|---|---|
  | `openai/gpt-4o-transcribe` | US$ 0,009/h | **US$ 0,178/h** | 1,8 s |
  | `openai/gpt-4o-mini-transcribe` | US$ 0,005/h | **US$ 0,096/h** | 1,9 s |
  | `google/gemini-3.5-transcribe` | US$ 0,007/h | **US$ 0,296/h** | 3,2 s |
  | `openai/whisper-large-v3-turbo` (rota padrão) | US$ 0,012/h | **US$ 0,040/h** | 1,6 s |
  | `nvidia/nemotron-3.5-asr-streaming…` | US$ 0,012/h | **US$ 0,012/h** | 1,9 s |
  | **Groq direto** (fora do OpenRouter) | US$ 0,04/h (publicado) | cota grátis; US$ 0,04/h no pago | **0,65 s** |

  Sobre preço: o payload do OpenRouter só traz `pricing.prompt`, sem informar quantos tokens de
  áudio existem por segundo. Onde o valor confere com a tabela pública do provedor, a unidade é
  **US$ por segundo de áudio** (`whisper-1` = 0,0001/s = US$ 0,006/min; `deepgram/nova-3` =
  0,0000717/s = US$ 0,0043/min; `google/chirp-3` = 0,0002667/s = US$ 0,016/min). Nos demais
  (ex.: `openai/gpt-4o-transcribe` = 0,0000025) a unidade **não foi validada aqui** — o número não
  bate com o preço público por minuto, então trate como “unidade do provedor” e confira na página
  do modelo antes de estimar custo. Nenhum preço foi testado com tráfego real: a chave usada está
  com limite zero. Modelos com `supports_diarization` (Deepgram Nova-3, NVIDIA Nemotron 3.5)
  marcam quem falou.

  Atenção: `GET /api/v1/models` (432+ modelos) **não** lista esses modelos de transcrição — o
  botão `Listar…` avisa isso e nunca sobrescreve o modelo já configurado. Os 52 modelos com
  modalidade `audio` nesse catálogo são LLMs multimodais de chat, **não** servem para esta rota
  (verificado: `openai/gpt-audio` é recusado pela rota de transcrição como “model does not
  exist”). Validação usada: `POST /api/v1/audio/transcriptions` responde 400 “does not exist”
  para id inválido e 403 de limite de crédito para id válido — o OpenRouter valida o modelo
  antes de cobrar.
- **NVIDIA NIM**: o preset aponta para um host de função NVCF, que exige uma função habilitada na
  conta NGC. Medido nesta máquina com uma chave `nvapi-`: a chave **autentica** no catálogo
  (`GET https://integrate.api.nvidia.com/v1/models` → 200, 30 modelos), mas esse host **não expõe
  rota de áudio** (`POST /v1/audio/transcriptions` → 404) e a lista não traz nenhum modelo ASR; a
  função NVCF do preset responde **403 “Authorization failed”**. Ou seja: NVIDIA direto só com
  entitlement NVCF; sem isso, use os modelos NVIDIA **via OpenRouter**
  (`nvidia/nemotron-3.5-transcribe`, com diarização, ou `nvidia/parakeet-tdt-0.6b-v3`). NIM
  auto-hospedado exigiria GPU com ~8–16 GB de VRAM (esta máquina tem MX110 2 GB).
  Sondagem registrada (WAV de 1 s, modelos `nvidia/parakeet-tdt-0.6b-v3` e `nvidia/canary-1b`):
  `integrate.api.nvidia.com/v1/audio/transcriptions` → 404; `ai.api.nvidia.com/v1/audio/transcriptions`
  → 404; host NVCF do preset, com e sem `/v1` → **403 “Authorization failed”** (a falha é de
  entitlement da função, antes do roteamento, então não há como distinguir modelo/rota ali).
- **Vosk**: 100% offline. O modelo não é baixado automaticamente fora da aba Provedor
  (`Baixar modelo Vosk pt-BR (32 MB)` → `%LOCALAPPDATA%\VozBridge\models\vosk-model-small-pt-0.3`).
  Precisão oficial do catálogo (WER, menor é melhor):

  | Modelo | Tamanho | WER coraa dev | WER cv test | Licença |
  |---|---|---|---|---|
  | `vosk-model-small-pt-0.3` (padrão) | 31 MB | 68,92 | 32,60 | Apache 2.0 |
  | `vosk-model-pt-fb-v0.1.1-20220516_2113` | 1,6 GB | 54,34 | 27,70 | GPLv3 (FalaBrazil) |

  **Modelo grande: exige remover `rescore/`.** O pacote `vosk-model-pt-fb-v0.1.1-20220516_2113`
  traz um grafo CARPA (`rescore/G.carpa` + `G.fst`) que faz o nativo do Vosk **crashar** com
  access violation (`0xC0000005`) no Windows — testado com as nativas 0.3.38 e 0.3.45. Renomeie
  `rescore` para `rescore.disabled` dentro da pasta do modelo: sem ele o modelo carrega e
  transcreve normalmente (perde-se o rescoring, não o reconhecimento).

  Não existe modelo de pontuação/recasepunc para português no ecossistema Vosk (só en/ru/de):
  o texto sai **sem pontuação e sem maiúsculas** — isso não é defeito do app, é limite do modelo.
  O `Model` é mantido em cache por caminho (carregado no primeiro F9 e liberado ao sair); sem
  esse cache, o modelo grande custaria segundos de recarga a cada ditado.
- **Batch em geral**: a transcrição chega ~1–3 s após a pausa (segmentação por RMS + silêncio);
  o estado continua `Ditado ativo` e o texto é inserido quando chega. Utterances maiores que 60 s
  são cortadas em um envio.

## Vocabulário e correções

- Vocabulário (aba Vocabulário): até 100 termos, 50 caracteres cada. No xAI vira `keyterm`
  repetido; nos batch vira `prompt` (limite 1000 caracteres).
- Correções (aba Correções): grade `De` → `Para`, aplicada **apenas em palavras inteiras**,
  sem diferenciar maiúsculas/minúsculas, uma passada, regra mais longa primeiro. Lista vazia não
  altera nada.
- Junção de blocos: quando dois textos seguidos vão para a mesma janela, o app insere um espaço
  se o anterior não terminar em espaço/quebra e o novo não começar em espaço ou pontuação.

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
  `Herdr/EasyBudget/webhook/commit/VozBridge/Parakeet`, scores 2, 4 e 8, com e sem `bpe`:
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

### Medição com voz real (Herdr, pt-BR, i7-8565U)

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

**Não aprende acusticamente.** Nenhum modelo é treinado ou ajustado: o Vosk local é estático (não
existe adaptação online exposta na API) e os provedores de nuvem também não guardam seu áudio para
treino. O que existe — e funciona — são dois mecanismos explícitos:

| Mecanismo | Vale para | Efeito |
|---|---|---|
| **Correções** (`De` → `Para`) | todos os provedores | reescreve erros recorrentes após a transcrição, palavra inteira, case-insensitive |
| **Vocabulário** | xAI (`keyterm`) e batch (`prompt`) | enviesa o reconhecimento para nomes/jargão ANTES da transcrição |
| Vocabulário no **Vosk local** | — | **não tem efeito**: o modelo offline ignora termos; use Correções |
| Vocabulário no **Parakeet** | — | exposto no binding, mas **sem efeito medido** neste modelo (ver acima) |

Exemplo real (erros medidos nos testes com o Parakeet, já cadastrados nesta instalação):
`Voz Bride/Vós-Bride/vozbride → VozBridge`, `Erd/Erdra → Herdr`, `Azibudit/Yazibudit → EasyBudget`,
`Vebup/Vebok/Veboq/Vibok → webhook`, `Camit/Kamid/Kamita → commit`, `Nilmaros/Nómarus → números`.
São regras de palavra inteira: `Erdogan`, `vebupzinho` e `Camitinho` **não** são alterados (verificado).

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
  `keyEnv=NOME=SET|UNSET` (nunca o valor). xAI com chave conecta, espera `transcript.created`,
  envia 1 s de silêncio em frames de 100 ms, `finalize`, `audio.done` → `PASS`. Batch envia um WAV
  de 1 s de silêncio em memória → `PASS` em 2xx. Vosk carrega o modelo e processa 0,5 s de
  silêncio → `PASS`. Sem chave: `API alcançável, credencial ausente` + exit `2`.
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
| `--test-mic`, `--test-paste`, Vosk, smoke da bandeja/F9/Herdr | **bloqueado**: exigem executar o binário no Windows |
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

Antes do PR: `bash scripts/build.sh` precisa terminar sem erro e os modos de teste
(`--test-connection`, `--test-mic`, `--test-no-audio`) devem continuar passando. O projeto é
Windows/WSL-only (WinForms + P/Invoke), licenciado em MIT.

## Privacidade

- Áudio existe apenas em memória e é enviado ao provedor configurado (ou processado localmente no
  Vosk). Nenhum áudio é gravado, versionado ou enviado a outro destino.
- A fila de textos pendentes é apenas em memória; ao sair, o app pergunta antes de descartar.
- Nenhuma chave é gravada em disco ou em log; `keyEnv` aparece apenas como `SET`/`UNSET`.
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
  Stt/                        xAI streaming, batch OpenAI-compatível, Vosk local, WAV em memória
  Ui/                         ícone de status, formulário de configurações
scripts/build.sh              publica dist/ (pasta) e dist-single/ (arquivo único)
scripts/sandbox/prepare.sh    prepara teste em Windows Sandbox (sem SAC, mic + clipboard)
scripts/install-local.ps1     copia para %LOCALAPPDATA%, cria atalhos (sem admin, sem instalador)
scripts/sign.sh               assina os binários (osslsigncode + .pfx de CA, RFC3161)
installer/VozBridge.iss       instalador Inno Setup 6 (atalhos, autostart, desinstalador; não compilado aqui)
```
