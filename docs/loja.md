# Textos para a Microsoft Store

## Nome do produto
VozBridge

## Descrição curta (≤ 200 caracteres)
Ditado por voz em português brasileiro: aperte F9, fale e o texto aparece no campo em foco. Transcrição local (offline) ou em nuvem, sem gravar áudio e sem enviar Enter.

## Descrição completa
O VozBridge transforma fala em texto em qualquer aplicativo do Windows, sem sair do que você está
fazendo.

Aperte **F9**, fale e o texto é colado no campo que estava em foco — Notepad, navegador, editores de
código, chat e o terminal. Nada de Enter automático e nada de comandos executados: é texto, e só.

**Privacidade em primeiro lugar**
- Nenhum áudio vai para o disco.
- Com o provedor local (padrão), o reconhecimento acontece no seu computador e o áudio não sai dele.
- Sem telemetria e sem conta.

**Feito para português brasileiro**
- Reconhecedor NVIDIA Parakeet TDT com pontuação e acentuação.
- Vocabulário personalizado (até 100 termos) e correções automáticas palavra-a-palavra — bom para
  jargão técnico como Laravel, webhook, commit, branch.
- Sugestões para palavras fora do dicionário, com aplicação opcional.

**Como funciona no uso**
- Janela de destino fixa: o texto vai para a janela que estava em foco quando você apertou F9 e
  continua indo para ela até desligar o ditado.
- Trocar de janela não interrompe a captura: o microfone não é fechado nem reaberto; o texto fica
  na fila e entra quando você volta para a janela de destino.
- Quem preferir o modo "cada frase na janela em foco" desmarca **Fixar janela** em Configurações.
- Reconhecimento em CPU, sem placa de vídeo dedicada.
- Detecta o fim da fala automaticamente (Silero VAD), sem precisar apertar nada entre frases.
- Fila inteligente: se a janela de destino não estiver ativa, o texto entra quando você voltar.

**Funciona do jeito que você quer**
- Atalho principal configurável (padrão F9), emergência Ctrl+Shift+F9.
- Colagem com Ctrl+V ou Ctrl+Shift+V (para terminais).
- Provedores em nuvem opcionais (OpenRouter, OpenCode, NVIDIA NIM, endpoint próprio) — a chave pode
  ser colada na própria tela, salva criptografada para o seu usuário do Windows (sem variáveis de ambiente).
- Fica na bandeja do sistema, sem janela aberta.

## Recursos (bullets da listagem)
- Ditado em qualquer campo de texto do Windows
- Reconhecimento local offline (padrão) ou em nuvem
- Áudio nunca gravado em disco
- Vocabulário e correções personalizadas
- Fila de texto quando a janela de destino não está ativa
- Sem Enter automático, sem execução de comandos
- Configuração de atalho, colagem e sensibilidade

## Categorias sugeridas
Produtividade > Ferramentas do sistema  /  Utilitários e ferramentas

## Palavras-chave
ditado, voz, transcrição, português, speech-to-text, produtividade, acessibilidade, offline

## Capturas de tela (mínimo 1, 1366x768 ou maior)

Geradas pelo próprio app (`VozBridge.exe --capture-ui --out docs/capturas`), todas acima de 1366x768.
As capturas usam um **perfil demo** (correções e termos fictícios, caminho de modelo genérico) —
nunca o `settings.json` real de quem capturou.

| Arquivo | Conteúdo |
|---|---|
| `docs/capturas/configuracoes-1-geral.png` | aba Geral: atalho, colagem, pausa e segmentação |
| `docs/capturas/configuracoes-2-provedor.png` | aba Provedor: Parakeet local + download do modelo |
| `docs/capturas/configuracoes-3-vocabulario.png` | vocabulário (termos e sugestões) |
| `docs/capturas/configuracoes-4-correcoes.png` | correções palavra-a-palavra |
| `docs/capturas/primeira-execucao.png` | assistente de primeira execução (sem chave de API) |

Falta uma captura **do uso real** (texto colado no Notepad após F9) — essa precisa do app ditando.

## URL de privacidade
https://github.com/Jr-Web-Development/voz-bridge/blob/main/docs/privacidade.md

## URL de suporte
https://github.com/Jr-Web-Development/voz-bridge/issues

## Notas para certificação (Notes for certification)
Copie e ajuste conforme a submissão:

> Este aplicativo roda na bandeja do sistema e **não abre janela ao iniciar** — isso é intencional.
> Para abri-lo: clique no ícone na bandeja → "Configurações…".
>
> Como testar:
> 1. Clique com o botão direito no ícone da bandeja → "Testar microfone (3 s)" e fale: o medidor
>    mostra entrada de áudio. Nenhum áudio é gravado.
> 2. Abra o Notepad, deixe-o em foco, aperte F9, fale uma frase e pare. O texto aparece no Notepad.
> 3. F9 novamente desliga o ditado. Ctrl+Shift+F9 é a emergência.
>
> O texto é inserido via área de transferência + Ctrl+V — **nunca** Enter, nunca execução de comandos.
> O reconhecedor local (padrão) roda dentro do processo, sem rede. Provedores em nuvem são opcionais e
> exigem que o usuário configure a própria chave.
>
> Não há coleta de dados, telemetria ou conta de usuário.
