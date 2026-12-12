# Manual do VozBridge

Guia completo: como ditar, o que cada campo faz e o que fazer quando algo não funciona.

---

## 1. O que o VozBridge faz

Transforma fala em texto em **qualquer campo do Windows** — Notepad, navegador, editores de código, chat,
terminal — sem enviar Enter e sem executar comandos. O texto é colado com `Ctrl+V` no campo que estava
em foco quando você começou a ditar.

- **Padrão:** reconhecimento **local** (offline), sem chave e sem custo.
- **Opcional:** provedores em nuvem (OpenRouter, OpenCode, NVIDIA) ou endpoint próprio.

---

## 2. Primeira execução

1. Abra o VozBridge (menu Iniciar, ou o ícone da bandeja).
2. Na primeira vez aparece um assistente: clique em **“Baixar modelo agora (640 MB)”**.
   É um download único; depois o reconhecimento é offline.
3. Ao terminar, aparecem as instruções: abra um campo de texto, aperte **F9**, fale e pare.

Se a janela do assistente não aparecer, abra o menu da bandeja → **Configurações → Provedor** →
**Baixar modelo Parakeet (640 MB)**.

---

## 3. Como ditar

1. Clique no campo onde o texto deve entrar (Notepad, navegador, terminal…).
2. Aperte **F9**. O ícone da bandeja fica **verde**.
3. Fale normalmente. Ao parar por ~0,3 s, a frase é transcrita e colada.
4. Continue falando para mais frases; cada pausa gera uma colagem.
5. Aperte **F9** de novo para desligar.

**Atalhos**

| Tecla | O que faz |
|---|---|
| `F9` | Liga/desliga o ditado |
| `Ctrl+Shift+F9` | Emergência: cancela na hora, mantém o texto já capturado na fila |

**Regras de segurança do app:** nunca envia Enter, nunca executa comandos e nunca grava áudio em disco.

### Janela de destino: fixa (padrão)

O destino é decidido **no F9**: a janela que está em foco naquele momento. Enquanto o ditado estiver
ligado, é para lá que vai **todo** o texto.

- Trocar de janela **não muda o destino** e **não fecha o microfone** — a captura continua, sem
  fechar/reabrir o dispositivo de áudio (é isso que evita as travadas).
- Com outra janela em foco, o texto transcrito vai para a **fila em memória**; ao voltar para a janela
  de destino, ele é colado automaticamente. O menu da bandeja → **“Colar pendente na janela ativa”**
  força a colagem.
- Clicar na barra de tarefas, no desktop ou em um app sem destino não interrompe nada; só coloca o
  texto na fila.
- Mover o ponteiro do mouse não muda nada: o critério é o **foco da janela**, não a posição do cursor.

Para o comportamento **frase a frase** (cada fala vai para a janela que estiver em foco, pausando a
captura quando não houver janela de texto), desmarque **Configurações → Geral → “Fixar janela”** —
é o único ajuste que muda esse comportamento.

### Se você trocar de janela no meio

O texto não se perde: ele fica em uma **fila em memória** e é colado quando você volta para a janela de
destino. Para forçar, use o menu da bandeja → **“Colar pendente na janela ativa”**.

---

## 4. Menu da bandeja

Clique com o botão direito no ícone do VozBridge:

| Item | Para que serve |
|---|---|
| *Status* | Estado atual: desativado, ativo, erro, texto aguardando |
| **Ativar/Desativar ditado (F9)** | Mesmo que o atalho. Funciona pelo menu usando a **última janela ativa** |
| **Colar pendente na janela ativa** | Cola o texto que ficou na fila |
| **Limpar fila** | Descarta os textos pendentes |
| **Configurações…** | Abre a janela de configuração (4 abas) |
| **Testar microfone (3 s)** | Mostra o nível de áudio captado; nada é gravado |
| **Uso de memória/CPU** | Mostra o consumo do próprio app |
| **Liberar modelo da memória** | Devolve ~700 MB de RAM; o próximo F9 recarrega (alguns segundos) |
| **Ajuda e sobre…** | Passo a passo resumido, versão, créditos e links |
| **Sair** | Fecha o app (com ditado ativo, encerra sem travar) |

**Cores do ícone:** cinza = desativado · verde = ditando · âmbar = conectando/aguardando colagem ·
vermelho = erro.

---

## 5. Configurações — aba Geral

| Campo | O que significa |
|---|---|
| **Atalho principal** | Tecla que liga/desliga o ditado (padrão `F9`). Use **Capturar…** e aperte a tecla desejada. Se outra pessoa/app já usa a tecla, o app avisa que está em uso. |
| **Emergência (fixo)** | `Ctrl+Shift+F9`. Não é configurável: serve para parar tudo imediatamente. |
| **Tecla de colagem** | `Ctrl+V` (padrão) ou `Ctrl+Shift+V`. Terminais às vezes interceptam `Ctrl+V`; nesse caso use `Ctrl+Shift+V`. |
| **Pausa que encerra a frase (ms)** | Silêncio necessário para considerar a frase terminada. Menor = resposta mais rápida, porém mais risco de cortar em pausas de respiração. Recomendado **300 ms**. |
| **Limiar de fala (RMS)** | Nível mínimo de volume para considerar que há fala. Só é usado quando a segmentação por VAD está **desligada**. Número maior = precisa falar mais alto. |
| **Segmentação (Silero VAD)** | Liga o detector de voz baseado em modelo (recomendado). Ele distingue fala de ruído e permite pausas menores sem cortar palavras. |
| **Limiar do Silero VAD** | Sensibilidade do detector (0,05–0,95). **Menor** = mais sensível, quebra frases em pausas curtas; **maior** = funde frases. Padrão 0,30. |

---

## 6. Configurações — aba Provedor

| Campo | O que significa |
|---|---|
| **Provedor** | Quem transcreve. `Parakeet local` = offline, grátis (recomendado). Os demais usam internet e chave. |
| **Base URL** | Endereço do provedor em nuvem (só aparece para provedores de nuvem). |
| **Modelo** | Nome do modelo do provedor (ex.: `x-ai/grok-stt-2.0`). Botão **Listar…** consulta o catálogo. |
| **Chave salva como** | Nome fixo onde a chave fica guardada (ex.: `OPENROUTER_API_KEY`). **Somente leitura** — não é campo para digitar. |
| **Chave de API (neste PC)** | Cole aqui a chave e clique **Salvar chave**. Ela é criptografada com **DPAPI** e vale só para o seu usuário do Windows. **Não** é preciso criar variável de ambiente. |
| **Idioma** | Idioma enviado ao provedor (ex.: `pt`). |
| **Enviar prompt/vocabulário** | Manda seus termos como dica ao provedor de nuvem. Não tem efeito no modelo local. |
| **Modelo local** | Pasta do modelo Parakeet: `parakeet-enc.onnx`, `parakeet-dec.onnx`, `parakeet-join.onnx`, `parakeet-tokens.txt`. Use **Procurar…** para escolher ou **Baixar modelo** para obter o oficial. Pasta inválida é recusada ao salvar. |

---

## 7. Configurações — aba Vocabulário

- **Termos**: nomes, siglas e palavras que você usa (ex.: `webhook`, `EasyBudget`, `Parakeet`).
  Limite: 100 termos de até 50 caracteres.
  - Em **provedores de nuvem**, os termos são enviados como dica de vocabulário.
  - No **modelo local**, não mudam o reconhecimento — mas evitam que a palavra volte à lista de revisão.
- **Palavras para revisar**: tudo que o reconhecedor devolveu **fora do dicionário pt-BR**, com a
  contagem de vezes. Ações:
  - **Corrigir palavra…** — grava a grafia correta como regra em **Correções** (vale para os próximos ditados).
  - **Adicionar ao vocabulário** — para termos corretos que são nomes próprios/siglas.
  - **Ignorar** — descarta só aquele item.
  - **Limpar lista** — zera a lista.

---

## 8. Configurações — aba Correções

Regras **De → Para**, aplicadas palavra inteira, sem diferenciar maiúsculas/minúsculas, depois da
transcrição e antes da colagem. Exemplo: `Vebup → webhook`, `Erd → herdr`.

É o recurso mais eficaz para jargão: o modelo continua ouvindo o mesmo, mas o texto sai corrigido. Vale
nos modelos local e nuvem.

---

## 9. Ajuda e Sobre

Menu da bandeja → **Ajuda e sobre…**: resumo de uso, explicação de onde ajustar correções, aviso de
privacidade, versão instalada, créditos (**NVIDIA Parakeet, CC-BY-4.0**) e links para a política de
privacidade e para este manual.

---

## 10. Privacidade

- O áudio é capturado **só enquanto o ditado está ativo** e fica **apenas em memória**.
- **Nenhum áudio é gravado em disco** (nem temporário).
- No modo padrão (local), o áudio **não sai da máquina**.
- Se você configurar um provedor em nuvem, o áudio da frase é enviado **a esse provedor**, conforme a
  política dele.
- O texto não é registrado em log: o log guarda apenas tamanho em caracteres e o título da janela.
- Chaves ficam criptografadas com DPAPI (usuário atual) em `%APPDATA%\VozBridge\keys.json`.

---

## 11. Problemas comuns

| Sintoma | Causa provável | Solução |
|---|---|---|
| Nada acontece ao apertar F9 | O atalho está em uso por outro app | Configurações → Geral → **Capturar…** e escolha outra tecla |
| “Foque a janela de destino” | Nenhuma janela de texto está em foco | Clique no campo antes de apertar F9 |
| Texto não aparece na janela | Você trocou de janela durante a fala | Volte à janela; o texto entra. Se não, *Colar pendente* |
| “Variável … não definida” | Provedor em nuvem sem chave | Cole a chave em **Chave API (neste PC)** e salve |
| Pediu para baixar modelo | Modelo local ausente | Configurações → Provedor → **Baixar modelo Parakeet** |
| Microfone sem sinal | Privacidade do Windows bloqueando | Configurações do Windows → Privacidade → Microfone → permitir apps da área de trabalho |
| Frases cortadas no meio | Pausa de encerramento muito curta | Aumente **Pausa que encerra a frase** para 350–400 ms |
| Acentuação/pontuação estranha | Provedor ou idioma diferente | Confira **Idioma** = `pt` e o provedor selecionado |
| Não cola no terminal | Terminal intercepta `Ctrl+V` | Configurações → Geral → **Tecla de colagem** = `Ctrl+Shift+V` |
| Ícone sumiu | Ícones ocultos da bandeja | Clique na seta da área de notificação; fixe o ícone |

---

## 12. Perguntas frequentes

**O app aprende meu jeito de falar?** Não no sentido de treinar o modelo. O que existe são **Correções**
(regras determinísticas) e o **Vocabulário** — o efeito prático é o texto sair certo nos próximos ditados.

**Preciso de internet?** Só na primeira execução (baixar o modelo) e se você escolher provedor em nuvem.

**Preciso criar variável de ambiente?** Não. Use **Chave de API (neste PC)**.

**Qual a diferença entre Vocabulário e Correções?** Vocabulário é lista de termos (envia dica ao provedor
em nuvem); Correções é mapeamento “ouvi errado → escreva assim”, que vale sempre.

**Onde ficam meus dados?** `%APPDATA%\VozBridge\settings.json` (configurações), `keys.json` (chaves
criptografadas) e o modelo em `%LOCALAPPDATA%\VozBridge\models`.

**Posso usar em qualquer app?** Sim, desde que o campo aceite colar texto. Apps executados como
administrador exigem que o VozBridge também esteja elevado.
