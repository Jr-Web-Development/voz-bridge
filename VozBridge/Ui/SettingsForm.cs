using VozBridge.Config;
using VozBridge.Input;
using VozBridge.Stt;

namespace VozBridge.Ui;

/// <summary>Configurações em abas: Geral, Provedor, Vocabulário e Correções.</summary>
public sealed class SettingsForm : Form
{
    private readonly AppSettings _working;
    private readonly Func<string, (bool Ok, string? Error)> _testHotkey;

    private readonly TextBox _hotkeyBox = new();
    private readonly ComboBox _pasteChord = new();
    private readonly NumericUpDown _endpointing = new();
    private readonly NumericUpDown _threshold = new();
    private readonly TextBox _apiKey = new() { UseSystemPasswordChar = true, Width = 260 };
    private readonly Button _saveKey = new() { Text = "Salvar chave", AutoSize = true };
    private readonly Button _browseModel = new() { Text = "Procurar…", AutoSize = true };
    private readonly Button _removeKey = new() { Text = "Remover", AutoSize = true };
    private readonly Label _keyStatus = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly CheckBox _useVad = new() { Text = "Silero VAD (recomendado)", AutoSize = true };
    private readonly NumericUpDown _vadThreshold = new();

    private readonly ComboBox _providerCombo = new();
    private readonly TextBox _baseUrl = new();
    private readonly ComboBox _model = new();
    private readonly Button _listModels = new() { Text = "Listar…", AutoSize = true };
    private readonly Label _modelStatus = new();
    private readonly TextBox _keyEnv = new();
    private readonly Label _keyEnvValue = new() { AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    private readonly Label _keyEnvHint = new();
    private readonly TextBox _language = new();
    private readonly CheckBox _sendPrompt = new();
    private readonly TextBox _voskPath = new();
    private readonly Button _voskDownload = new();
    private readonly Label _voskStatus = new();

    private readonly ListBox _termList = new();
    private readonly TextBox _termInput = new();
    private readonly Label _termInfo = new();
    private readonly Label _termsHint = new();

    private readonly DataGridView _correctionsGrid = new();
    private readonly ListBox _pendingWords = new();
    private readonly Label _pendingInfo = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly Button _wordsDownload = new() { Text = "Baixar lista de palavras pt-BR (3 MB)", AutoSize = true };
    private readonly CheckBox _autoApply = new()
    {
        Text = "Aplicar sugestões automaticamente (só erros de 1 letra, ≥5 letras)",
        AutoSize = true,
    };
    private readonly CheckBox _janelaFixa = new()
    {
        Text = "Fixar janela: todo o texto vai para a janela onde o ditado foi ativado (recomendado)",
        AutoSize = true,
    };
    private readonly CheckBox _techPack = new()
    {
        Text = $"Aplicar pacote técnico embutido ({TechLexicon.KnownMisrecognitions.Count} regras fixas de programação)",
        AutoSize = true,
    };
    private readonly Label _wordsStatus = new();

    private bool _capturingHotkey;
    private bool _loadingProvider;
    private string? _loadedProviderId;
    private bool _downloadingModel;

    public SettingsForm(AppSettings settings, Func<string, (bool Ok, string? Error)> testHotkey)
    {
        _testHotkey = testHotkey;
        _working = settings.Clone();

        Text = "Configurações — VozBridge";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 540);
        KeyPreview = true;

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildGeneralTab());
        tabs.TabPages.Add(BuildProviderTab());
        tabs.TabPages.Add(BuildTermsTab());
        tabs.TabPages.Add(BuildCorrectionsTab());

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Height = 44,
            Padding = new Padding(8),
        };

        var save = new Button { Text = "Salvar", Width = 110, DialogResult = DialogResult.None };
        save.Click += OnSave;
        var cancel = new Button { Text = "Cancelar", Width = 110, DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);

        Controls.Add(tabs);

        var versao = new Label
        {
            Text = $"VozBridge {HelpForm.Versao()} · modelo NVIDIA Parakeet (CC-BY-4.0)",
            AutoSize = true,
            Dock = DockStyle.Bottom,
            ForeColor = SystemColors.GrayText,
            Padding = new Padding(8, 2, 0, 4),
        };
        Controls.Add(versao);
        Controls.Add(buttons);
        AcceptButton = save;
        CancelButton = cancel;

        LoadSettingsIntoControls();
    }

    public AppSettings Result => _working;

    private TabPage BuildGeneralTab()
    {
        var page = new TabPage("Geral");
        var table = NewTable();

        _hotkeyBox.ReadOnly = true;
        _hotkeyBox.Width = 160;
        var capture = new Button { Text = "Capturar…", Width = 100 };
        capture.Click += (_, _) =>
        {
            _capturingHotkey = true;
            _hotkeyBox.Text = "Pressione as teclas…";
            _hotkeyBox.Focus();
        };

        var hotkeyRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        hotkeyRow.Controls.Add(_hotkeyBox);
        hotkeyRow.Controls.Add(capture);

        AddRow(table, "Atalho principal", hotkeyRow);
        AddHint(table, "Tecla que liga e desliga o ditado. Clique em Capturar… e aperte a tecla desejada.");
        AddRow(table, "Emergência (fixo)", new Label
        {
            Text = AppSettings.EmergencyHotkey,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(0, 6, 0, 0),
        });

        AddHint(table, "Interrompe o ditado na hora, sem perder o texto que já foi capturado.");
        _pasteChord.DropDownStyle = ComboBoxStyle.DropDownList;
        _pasteChord.Items.AddRange(new object[] { "Ctrl+V", "Ctrl+Shift+V" });
        _pasteChord.Width = 160;
        AddRow(table, "Tecla de colagem", _pasteChord);
        AddHint(table, "Em terminais que ignoram Ctrl+V, use Ctrl+Shift+V.");

        _janelaFixa.Checked = _working.FixedTargetWindow;
        AddRow(table, "Janela de destino", _janelaFixa);
        AddHint(table, "Ligado: o alvo é fixado no F9 e o microfone nunca é fechado ao trocar de "
                     + "janela. Desligado: cada frase vai para a janela que estiver em foco.");

        _endpointing.Minimum = AppSettings.MinEndpointingMs;
        _endpointing.Maximum = AppSettings.MaxEndpointingMs;
        _endpointing.Increment = 50;
        _endpointing.Width = 100;
        AddRow(table, "Pausa que encerra a frase (ms)", _endpointing);
        AddHint(table, "Silêncio que fecha a frase. Menor = resposta mais rápida e mais risco de cortar "
                     + "em pausas curtas. Recomendado 300 ms.");

        _threshold.Minimum = AppSettings.MinSpeechThreshold;
        _threshold.Maximum = AppSettings.MaxSpeechThreshold;
        _threshold.Increment = 50;
        _threshold.Width = 100;
        AddRow(table, "Sensibilidade do microfone (modo RMS)", _threshold);
        AddHint(table, "Volume mínimo para contar como fala. Só vale quando o Silero VAD está desligado.");

        AddRow(table, "Segmentação", _useVad);
        AddHint(table, "Detector de voz que separa fala de ruído (recomendado). Desmarcado, usa o volume (RMS).");

        _vadThreshold.DecimalPlaces = 2;
        _vadThreshold.Increment = 0.05m;
        _vadThreshold.Minimum = 0.05m;
        _vadThreshold.Maximum = 0.95m;
        _vadThreshold.Width = 100;
        AddRow(table, "Limiar do Silero VAD", _vadThreshold);
        AddHint(table, "Faixa 0,05–0,95. Menor corta em pausas mais curtas; maior junta frases.");

        if (!File.Exists(SherpaLocalProvider.SileroVadPath))
        {
            _useVad.Text = "Silero VAD (modelo ausente: baixe silero_vad.onnx)";
        }

        FinishTable(table);
        page.Controls.Add(table);
        return page;
    }

    private TabPage BuildProviderTab()
    {
        var page = new TabPage("Provedor");
        var table = NewTable();

        _providerCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _providerCombo.Width = 300;
        foreach (var preset in ProviderPresets.All)
        {
            _providerCombo.Items.Add(new ProviderItem(preset));
        }

        _providerCombo.SelectedIndexChanged += OnProviderChanged;
        AddRow(table, "Provedor", _providerCombo);

        _baseUrl.Width = 380;
        AddRow(table, "Base URL", _baseUrl);
        AddHint(table, "Endereço do provedor em nuvem (aparece só para provedores que usam internet).");

        _model.DropDownStyle = ComboBoxStyle.DropDown;
        _model.Width = 300;
        var modelRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        modelRow.Controls.Add(_model);
        modelRow.Controls.Add(_listModels);
        AddRow(table, "Modelo", modelRow);
        AddHint(table, "Nome do modelo do provedor. Use Listar… para consultar o catálogo.");
        _listModels.Click += OnListModels;

        _modelStatus.AutoSize = true;
        _modelStatus.ForeColor = SystemColors.GrayText;
        AddRow(table, "", _modelStatus);

        _keyEnv.Width = 380;
        var keyEnvRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        keyEnvRow.Controls.Add(_keyEnvValue);
        keyEnvRow.Controls.Add(_keyEnv);
        AddRow(table, "Chave salva como", keyEnvRow);

        _keyEnvHint.AutoSize = true;
        _keyEnvHint.MaximumSize = new Size(560, 0);
        _keyEnvHint.ForeColor = SystemColors.GrayText;
        _keyEnvHint.Text = "Nome fixo do provedor; a chave fica salva sob ele.";
        AddRow(table, "", _keyEnvHint);

        // Usuário comum não cria variável de ambiente: digita a chave aqui e ela fica
        // criptografada (DPAPI) para a conta do Windows dele.
        var keyRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        _saveKey.Click += (_, _) => SaveApiKey();
        _removeKey.Click += (_, _) => RemoveApiKey();
        keyRow.Controls.Add(_apiKey);
        keyRow.Controls.Add(_saveKey);
        keyRow.Controls.Add(_removeKey);
        AddRow(table, "Chave de API (neste PC)", keyRow);
        AddRow(table, "", _keyStatus);

        _language.Width = 120;
        AddRow(table, "Idioma", _language);
        AddHint(table, "Idioma enviado ao provedor (ex.: pt). Não afeta o modelo local.");

        _sendPrompt.Text = "Enviar prompt/vocabulário";
        _sendPrompt.Enabled = true;
        _sendPrompt.AutoSize = true;
        AddRow(table, "", _sendPrompt);
        AddHint(table, "Envia seus termos como dica ao provedor em nuvem. O modelo local não usa vocabulário.");

        // Campo da pasta do modelo Parakeet; WrapContents evita que o botão seja cortado
        // seja cortado quando a janela é estreita (a captura da Store usa 1400 px, mas o
        // usuário pode redimensionar).
        var voskRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        _voskPath.Width = 260;
        _voskDownload.Text = "Baixar modelo Parakeet (640 MB)";
        _voskDownload.AutoSize = true;
        _voskDownload.Click += OnDownloadModel;
        _browseModel.Click += (_, _) => EscolherPastaDoModelo();
        voskRow.Controls.Add(_voskPath);
        voskRow.Controls.Add(_browseModel);
        voskRow.Controls.Add(_voskDownload);
        AddRow(table, "Modelo local", voskRow);

        _voskStatus.AutoSize = true;
        _voskStatus.ForeColor = SystemColors.GrayText;
        AddRow(table, "", _voskStatus);

        FinishTable(table);
        page.Controls.Add(table);
        return page;
    }

    private void RefreshPendentes()
    {
        _pendingWords.BeginUpdate();
        _pendingWords.Items.Clear();
        foreach (var (palavra, vezes) in _working.PendingWords.OrderByDescending(kv => kv.Value).Take(200))
        {
            _pendingWords.Items.Add(vezes > 1 ? $"{palavra}  ({vezes}×)" : palavra);
        }

        _pendingWords.EndUpdate();

        _pendingInfo.Text = _pendingWords.Items.Count == 0
            ? "Nada pendente. Palavras desconhecidas aparecem aqui automaticamente durante o ditado."
            : $"{_pendingWords.Items.Count} palavra(s). Selecione e use \"Corrigir palavra…\".";
    }

    private void CorrigirPendente()
    {
        var escolhida = TextoSelecionado();
        if (escolhida is null)
        {
            _pendingInfo.Text = "Selecione uma palavra na lista.";
            return;
        }

        var correta = Ui.TextPrompt.Ask(
            "Corrigir palavra",
            $"Como \"{escolhida}\" deveria ser escrito?",
            SpellingHints.SuggestClosest(escolhida) ?? "",
            "Vira uma regra em Correções e passa a valer nos próximos ditados.");
        if (string.IsNullOrWhiteSpace(correta))
        {
            return;
        }

        _correctionsGrid.Rows.Add(escolhida, correta);
        _working.PendingWords.Remove(escolhida);
        _working.Corrections = ReadCorrections();
        RefreshPendentes();
        _pendingInfo.Text = $"Correção adicionada: {escolhida} → {correta} (aba Correções).";
    }

    /// <summary>
    /// Termo válido (nome próprio, sigla): entra no vocabulário para o reconhecedor ser enviesado,
    /// sem virar regra de correção. Só sai da lista de pendentes depois de entrar na lista de termos.
    /// </summary>
    private void AdicionarPendenteAoVocabulario()
    {
        var escolhida = TextoSelecionado();
        if (escolhida is null)
        {
            _pendingInfo.Text = "Selecione uma palavra na lista.";
            return;
        }

        if (escolhida.Length > AppSettings.MaxTermLength)
        {
            _pendingInfo.Text = $"Termo longo demais ({escolhida.Length} > {AppSettings.MaxTermLength} caracteres).";
            return;
        }

        if (_termList.Items.Count >= AppSettings.MaxTerms)
        {
            _pendingInfo.Text = $"Limite de {AppSettings.MaxTerms} termos atingido — remova um antes.";
            return;
        }

        if (!_termList.Items.Contains(escolhida))
        {
            _termList.Items.Add(escolhida);
        }

        _working.PendingWords.Remove(escolhida);
        RefreshPendentes();
        var localAgora = ProviderPresets.TransportOf(_working.ProviderId) == SttTransport.SherpaLocal;
        _pendingInfo.Text = localAgora
            ? $"\"{escolhida}\" adicionado ao vocabulário: não muda o que o modelo reconhece, mas a "
              + "palavra deixa de voltar para esta lista. Se a grafia continua saindo errada, crie a "
              + "regra em Correções."
            : $"\"{escolhida}\" adicionado ao vocabulário (também é enviado ao provedor como dica).";
    }

    private void IgnorarPendente()
    {
        var escolhida = TextoSelecionado();
        if (escolhida is null)
        {
            return;
        }

        _working.PendingWords.Remove(escolhida);
        RefreshPendentes();
    }

    private string? TextoSelecionado()
    {
        if (_pendingWords.SelectedItem is not string texto)
        {
            return null;
        }

        var partes = texto.Split("  (");
        return partes[0].Trim();
    }

    private TabPage BuildTermsTab()
    {
        var page = new TabPage("Vocabulário");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _termList.Dock = DockStyle.Fill;
        _termList.IntegralHeight = false;
        layout.Controls.Add(_termList, 0, 0);

        var inputRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        _termInput.Width = 320;
        var add = new Button { Text = "Adicionar", AutoSize = true };
        add.Click += OnAddTerm;
        var remove = new Button { Text = "Remover", AutoSize = true };
        remove.Click += OnRemoveTerm;
        inputRow.Controls.Add(_termInput);
        inputRow.Controls.Add(add);
        inputRow.Controls.Add(remove);
        layout.Controls.Add(inputRow, 0, 1);

        _termInfo.AutoSize = true;
        _termInfo.ForeColor = SystemColors.GrayText;
        layout.Controls.Add(_termInfo, 0, 2);

        _termsHint.AutoSize = true;
        _termsHint.MaximumSize = new Size(560, 0);
        _termsHint.ForeColor = SystemColors.GrayText;
        layout.Controls.Add(_termsHint, 0, 3);

        var revisar = new GroupBox
        {
            Text = "Palavras para revisar (o reconhecedor devolveu fora do dicionário)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8),
        };

        _pendingWords.Dock = DockStyle.Fill;
        _pendingWords.IntegralHeight = false;
        revisar.Controls.Add(_pendingWords);

        var acoes = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom, WrapContents = true };
        var corrigir = new Button { Text = "Corrigir palavra…", AutoSize = true };
        corrigir.Click += (_, _) => CorrigirPendente();
        var aoVocabulario = new Button { Text = "Adicionar ao vocabulário", AutoSize = true };
        aoVocabulario.Click += (_, _) => AdicionarPendenteAoVocabulario();
        var ignorar = new Button { Text = "Ignorar", AutoSize = true };
        ignorar.Click += (_, _) => IgnorarPendente();
        var limpar = new Button { Text = "Limpar lista", AutoSize = true };
        limpar.Click += (_, _) =>
        {
            _working.PendingWords.Clear();
            RefreshPendentes();
        };
        _pendingInfo.AutoSize = true;
        _pendingInfo.MaximumSize = new Size(700, 0);
        acoes.Controls.Add(corrigir);
        acoes.Controls.Add(aoVocabulario);
        acoes.Controls.Add(ignorar);
        acoes.Controls.Add(limpar);
        revisar.Controls.Add(acoes);
        revisar.Controls.Add(_pendingInfo);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
        };
        split.Panel1.Controls.Add(layout);
        split.Panel2.Controls.Add(revisar);
        page.Controls.Add(split);

        return page;
    }

    private TabPage BuildCorrectionsTab()
    {
        var page = new TabPage("Correções");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(8),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _correctionsGrid.Dock = DockStyle.Fill;
        _correctionsGrid.AllowUserToAddRows = true;
        _correctionsGrid.AllowUserToDeleteRows = true;
        _correctionsGrid.RowHeadersVisible = false;
        _correctionsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _correctionsGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "From",
            HeaderText = "De (palavra inteira)",
            FillWeight = 50,
        });
        _correctionsGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "To",
            HeaderText = "Para",
            FillWeight = 50,
        });
        layout.Controls.Add(_correctionsGrid, 0, 0);

        var bottom = new FlowLayoutPanel { AutoSize = true, WrapContents = true, FlowDirection = FlowDirection.TopDown };
        var origemPacote = new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Text = "O pacote embutido é uma lista fixa no código do app (ex.: kamit→commit, Vebop→webhook, "
                + "herder→herdr). É igual para todos os usuários: não lê seus dados, não usa a internet.",
        };
        var hint = new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Text = "Aplicado apenas em palavras inteiras, sem diferenciar maiúsculas/minúsculas. "
                + "Com a lista pt-BR instalada, o log aponta as palavras fora do dicionário "
                + "(ex.: Yazibudit) para você cadastrar aqui.",
        };
        _wordsStatus.AutoSize = true;
        _wordsStatus.ForeColor = SystemColors.GrayText;
        _techPack.Checked = _working.EnableTechPack;
        _wordsStatus.Text = File.Exists(VozBridge.Config.SpellingHints.DefaultWordsPath)
            ? "Lista pt-BR instalada."
            : "Lista pt-BR ausente: o log não apontará palavras suspeitas.";
        _wordsDownload.Click += OnDownloadWords;
        var pacoteTecnico = new Button { Text = "Adicionar pacote de termos técnicos", AutoSize = true };
        pacoteTecnico.Click += (_, _) => AdicionarPacoteTecnico();
        bottom.Controls.Add(hint);
        bottom.Controls.Add(origemPacote);
        bottom.Controls.Add(_techPack);
        bottom.Controls.Add(pacoteTecnico);
        bottom.Controls.Add(_autoApply);
        bottom.Controls.Add(_wordsDownload);
        bottom.Controls.Add(_wordsStatus);
        layout.Controls.Add(bottom, 0, 1);

        page.Controls.Add(layout);
        return page;
    }

    private static TableLayoutPanel NewTable()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(12),
            AutoScroll = true,   // conteúdo pode passar da altura em DPI alto: precisa rolar
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    /// <summary>Linha de texto cinza abaixo de um campo, explicando o que ele faz.</summary>
    private static void AddHint(TableLayoutPanel table, string text, int column = 1)
    {
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var row = table.RowStyles.Count - 1;
        if (table.RowCount < row + 1)
        {
            table.RowCount = row + 1;
        }

        table.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(620, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 10),
            Anchor = AnchorStyles.Left | AnchorStyles.Top,
        }, column, row);
    }

    /// <summary>
    /// Adiciona uma linha final vazia com 100% da sobra. Sem isso, o TableLayoutPanel Dock=Fill
    /// estica a última linha e o texto dela aparece centrado no rodapé, longe do campo.
    /// </summary>
    private static void FinishTable(TableLayoutPanel table)
    {
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowCount = table.RowStyles.Count;
    }

    private static void AddRow(TableLayoutPanel table, string label, Control control)
    {
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var row = table.RowStyles.Count - 1;
        if (table.RowCount < row + 1)
        {
            table.RowCount = row + 1;
        }

        if (!string.IsNullOrEmpty(label))
        {
            table.Controls.Add(new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Padding = new Padding(0, 6, 0, 0),
            }, 0, row);
        }

        control.Anchor = AnchorStyles.Left | AnchorStyles.Top;
        table.Controls.Add(control, 1, row);
    }

    private void LoadSettingsIntoControls()
    {
        // (a lista depende de _working.PendingWords, carregado logo abaixo)
        _hotkeyBox.Text = _working.PrimaryHotkey;
        _pasteChord.SelectedItem = _working.PasteChord == "Ctrl+Shift+V" ? "Ctrl+Shift+V" : "Ctrl+V";
        _endpointing.Value = Math.Clamp(
            _working.EndpointingMs,
            (int)_endpointing.Minimum,
            (int)_endpointing.Maximum);
        _threshold.Value = Math.Clamp(
            _working.SpeechThreshold,
            (int)_threshold.Minimum,
            (int)_threshold.Maximum);
        _useVad.Checked = _working.UseSileroVad;
        _vadThreshold.Value = Math.Clamp(
            (decimal)_working.VadThreshold,
            _vadThreshold.Minimum,
            _vadThreshold.Maximum);

        var index = 0;
        for (var i = 0; i < _providerCombo.Items.Count; i++)
        {
            if (_providerCombo.Items[i] is ProviderItem item && item.Preset.Id == _working.ProviderId)
            {
                index = i;
                break;
            }
        }

        _providerCombo.SelectedIndex = index;

        _termList.Items.Clear();
        foreach (var term in _working.Terms)
        {
            _termList.Items.Add(term);
        }

        UpdateTermInfo();

        _autoApply.Checked = _working.AutoApplySuggestions;

        _correctionsGrid.Rows.Clear();
        foreach (var rule in _working.Corrections)
        {
            _correctionsGrid.Rows.Add(rule.From, rule.To);
        }

        RefreshPendentes();
    }

    private void OnProviderChanged(object? sender, EventArgs e)
    {
        if (_loadingProvider || _providerCombo.SelectedItem is not ProviderItem item)
        {
            return;
        }

        // Grava no provedor DONO dos valores atuais dos campos (o anterior), nunca no recém
        // selecionado: persistir no novo apagava a configuração dele com campos ainda vazios.
        if (_loadedProviderId is not null && _loadedProviderId != item.Preset.Id)
        {
            PersistProviderFields(_loadedProviderId);
        }

        var config = _working.ProviderOrDefault(item.Preset.Id);
        var transport = item.Preset.Transport;
        var isSherpa = transport == SttTransport.SherpaLocal;
        var local = isSherpa;

        _loadingProvider = true;
        _baseUrl.Text = config.BaseUrl;
        _model.Text = config.Model;
        _keyEnv.Text = config.KeyEnv;
        _language.Text = config.Language;
        _sendPrompt.Checked = config.SendPrompt;
        _voskPath.Text = string.IsNullOrWhiteSpace(config.ModelPath)
            ? ProviderPresets.DefaultParakeetModelPath()
            : config.ModelPath;
        _voskPath.Enabled = local;
        _browseModel.Enabled = local;
        _voskDownload.Enabled = local;
        _voskDownload.Text = "Baixar modelo Parakeet (640 MB)";
        _voskStatus.Text = isSherpa
                ? "Somente modelos Parakeet (pasta com encoder/decoder/joiner/tokens, ONNX int8). "
                  + "Para usar o nosso, clique em \"Baixar modelo Parakeet (640 MB)\"; ou aponte "
                  + "para uma pasta Parakeet que você já tenha."
                : "";
        _baseUrl.Enabled = !local;
        _model.Enabled = !local;
        _keyEnv.Enabled = !local;
        // Nome fixo por provedor: evita chave salva sob nome órfão quando o usuário renomeia.
        _keyEnv.ReadOnly = item.Preset.Id != "custom";
        var editavel = item.Preset.Id == "custom";
        _keyEnv.Visible = editavel;
        _keyEnvValue.Visible = !editavel;
        _keyEnvValue.Text = string.IsNullOrWhiteSpace(config.KeyEnv)
            ? (local ? "— (modelo local não usa chave)" : "— (sem nome definido)")
            : config.KeyEnv;
        _keyEnvHint.Text = local
            ? ""   // a dica "Modelo local não usa chave" já aparece no campo da chave
            : item.Preset.Id == "custom"
                ? "Personalizado: você escolhe o nome; a chave fica salva sob ele (DPAPI)."
                : "Nome fixo do provedor; a chave fica salva sob ele (DPAPI). "
                  + "Não é preciso criar variável de ambiente.";
        _keyEnv.BackColor = _keyEnv.ReadOnly ? SystemColors.Control : SystemColors.Window;
        _language.Enabled = !local;
        _sendPrompt.Enabled = !local;
        _apiKey.Enabled = !local;
        _saveKey.Enabled = !local;
        _removeKey.Enabled = !local;
        _apiKey.Text = "";
        _keyStatus.Text = local
            ? "Modelo local não usa chave."
            : config.KeyEnv.Length == 0
                ? "Defina a variável da chave acima."
                : ApiKeyStore.HasSaved(config.KeyEnv)
                    ? $"Chave salva neste PC ({config.KeyEnv}). Digite outra para substituir."
                    : $"Sem chave salva ({config.KeyEnv}). Você pode colar aqui.";
        _listModels.Enabled = transport == SttTransport.OpenAiBatch;
        _termsHint.Text = local
            ? "Modelo local não usa vocabulário para reconhecer (não aprende seu jeito de falar), "
              + "mas termos aqui evitam que a palavra volte à lista de revisão. Para corrigir "
              + "erros recorrentes, use a aba Correções (De → Para)."
            : "Neste provedor o vocabulário é enviado para enviesar o reconhecimento "
              + "(keyterm/prompt). Correções continuam valendo para todos os provedores.";
        _modelStatus.Text = transport == SttTransport.OpenAiBatch
            ? "Use o botão Listar… para ver os modelos que o provedor expõe."
            : "Parakeet local não usa nome de modelo do servidor (é o arquivo em Modelo local).";
        _loadingProvider = false;
        _loadedProviderId = item.Preset.Id;
    }

    private string SelectedProviderId() =>
        _providerCombo.SelectedItem is ProviderItem item ? item.Preset.Id : _working.ProviderId;

    private void PersistProviderFields(string providerId)
    {
        var config = _working.ProviderOrDefault(providerId);
        config.BaseUrl = _baseUrl.Text.Trim();
        config.Model = (_model.Text ?? "").Trim();
        config.KeyEnv = _keyEnv.Text.Trim();
        config.Language = _language.Text.Trim();
        config.SendPrompt = _sendPrompt.Checked;
        if (ProviderPresets.TransportOf(providerId) == SttTransport.SherpaLocal)
        {
            // Caminho do modelo só existe nos provedores locais; não contaminar os outros presets.
            config.ModelPath = _voskPath.Text.Trim();
        }
    }

    private void OnAddTerm(object? sender, EventArgs e)
    {
        var value = _termInput.Text.Trim();
        if (value.Length == 0)
        {
            return;
        }

        if (value.Length > AppSettings.MaxTermLength)
        {
            Warn($"Cada termo deve ter no máximo {AppSettings.MaxTermLength} caracteres.");
            return;
        }

        if (_termList.Items.Count >= AppSettings.MaxTerms)
        {
            Warn($"Máximo de {AppSettings.MaxTerms} termos; excedente é ignorado.");
            return;
        }

        if (_termList.Items.Cast<string>().Any(t => string.Equals(t, value, StringComparison.OrdinalIgnoreCase)))
        {
            _termInput.Clear();
            return;
        }

        _termList.Items.Add(value);
        _termInput.Clear();
        UpdateTermInfo();
    }

    private void OnRemoveTerm(object? sender, EventArgs e)
    {
        if (_termList.SelectedIndex >= 0)
        {
            _termList.Items.RemoveAt(_termList.SelectedIndex);
            UpdateTermInfo();
        }
    }

    private void UpdateTermInfo() =>
        _termInfo.Text = $"{_termList.Items.Count}/{AppSettings.MaxTerms} termos (máx. {AppSettings.MaxTermLength} caracteres cada).";

    private async void OnDownloadModel(object? sender, EventArgs e)
    {
        if (_downloadingModel)
        {
            return;
        }

        _downloadingModel = true;
        _voskDownload.Enabled = false;
        try
        {
            var modelsDir = Path.GetDirectoryName(_voskPath.Text.Trim()) ?? AppPaths.ModelsDir;
            if (string.IsNullOrWhiteSpace(modelsDir))
            {
                modelsDir = AppPaths.ModelsDir;
            }

            var progress = new Progress<string>(text => _voskStatus.Text = text);
            var preset = (_providerCombo.SelectedItem as ProviderItem)?.Preset;
            if (preset?.Transport != SttTransport.SherpaLocal)
            {
                _voskStatus.Text = "Este provedor não usa modelo local.";
                return;
            }

            var path = await ParakeetModelDownloader.EnsureModelAsync(
                string.IsNullOrWhiteSpace(_voskPath.Text.Trim())
                    ? ProviderPresets.DefaultParakeetModelPath()
                    : _voskPath.Text.Trim(),
                progress,
                CancellationToken.None);
            _voskPath.Text = path;
            _voskStatus.Text = $"Modelo pronto: {path}";
        }
        catch (Exception ex)
        {
            _voskStatus.Text = $"Falha ao baixar o modelo: {ex.Message}";
            Diagnostics.Log.Error("Download do modelo local falhou", ex);
        }
        finally
        {
            _downloadingModel = false;
            _voskDownload.Enabled = true;
        }
    }

    private async void OnListModels(object? sender, EventArgs e)
    {
        var baseUrl = _baseUrl.Text.Trim();
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            Warn("Preencha a Base URL antes de listar os modelos.");
            return;
        }

        _listModels.Enabled = false;
        _modelStatus.Text = "Consultando modelos…";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var key = Environment.GetEnvironmentVariable(_keyEnv.Text.Trim())?.Trim();
            if (!string.IsNullOrEmpty(key))
            {
                http.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
            }

            var root = baseUrl.TrimEnd('/');

            async Task<(bool Ok, int Status, List<string> Ids, string Body)> Fetch(string url)
            {
                using var response = await http.GetAsync(url);
                var body = await response.Content.ReadAsStringAsync();
                return (response.IsSuccessStatusCode, (int)response.StatusCode, ParseModelIds(body), body);
            }

            // O catálogo do OpenRouter aceita ?output_modalities=transcription (468 -> 30). Mas há
            // provedores que IGNORAM o parâmetro e devolvem o catálogo inteiro com 200 (OpenCode:
            // 110 com e sem filtro); nesse caso usar a lista filtrada ofereceria LLMs de chat como
            // se fossem STT. Só aceitamos o filtro quando ele de fato reduz o catálogo.
            var full = await Fetch($"{root}/models");
            if (!full.Ok)
            {
                _modelStatus.Text = $"{full.Status} ao listar: {Truncate(full.Body, 160)}";
                return;
            }

            var filtered = await Fetch($"{root}/models?output_modalities=transcription");
            var filterHonored = filtered.Ok
                && filtered.Ids.Count > 0
                && filtered.Ids.Count < full.Ids.Count;

            var ids = (filterHonored ? filtered.Ids : full.Ids)
                .Where(i => i.Length > 0)
                .Distinct()
                .OrderBy(i => i)
                .ToList();

            if (ids.Count == 0)
            {
                _modelStatus.Text = "O provedor não retornou modelos; digite o nome manualmente.";
                return;
            }

            // Sem filtro honrado, só entram ids com cara de transcrição: um LLM de chat aqui
            // quebraria a rota /audio/transcriptions (400 "does not exist").
            var speech = filterHonored ? ids : ids.Where(IsSpeechModel).ToList();
            _model.Items.Clear();

            if (speech.Count == 0)
            {
                _modelStatus.Text = filterHonored
                    ? "O provedor não listou modelos de transcrição — mantenha o modelo do preset."
                    : $"{ids.Count} modelo(s) no catálogo, nenhum de transcrição reconhecível e o "
                      + "provedor ignora o filtro de modalidade — mantenha o modelo do preset.";
                return;
            }

            foreach (var id in speech)
            {
                _model.Items.Add(id);
            }

            // Nunca sobrescrever um modelo já configurado; só preenche quando o campo está vazio.
            if (string.IsNullOrWhiteSpace(_model.Text))
            {
                _model.Text = speech[0];
            }

            _modelStatus.Text = filterHonored
                ? $"{speech.Count} modelo(s) de transcrição listados pelo provedor. Escolha na lista "
                  + "ou digite outro nome."
                : $"{speech.Count} modelo(s) de transcrição por nome, entre {ids.Count} do catálogo "
                  + "(o provedor ignora o filtro de modalidade).";
        }
        catch (Exception ex)
        {
            _modelStatus.Text = $"Falha ao listar modelos: {ex.Message}";
            Diagnostics.Log.Error("Listagem de modelos falhou", ex);
        }
        finally
        {
            _listModels.Enabled = true;
        }
    }

    private static List<string> ParseModelIds(string body)
    {
        var ids = new List<string>();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("data", out var data) &&
                data.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var id) &&
                        id.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        ids.Add(id.GetString() ?? "");
                    }
                }
            }
        }
        catch (System.Text.Json.JsonException ex)
        {
            Diagnostics.Log.Error("Resposta de catálogo inválida", ex);
        }

        return ids.Where(i => i.Length > 0).ToList();
    }

    private static bool IsSpeechModel(string id) =>
        id.Contains("stt", StringComparison.OrdinalIgnoreCase)
        || id.Contains("transcri", StringComparison.OrdinalIgnoreCase)
        || id.Contains("whisper", StringComparison.OrdinalIgnoreCase)
        || id.Contains("asr", StringComparison.OrdinalIgnoreCase)
        || id.Contains("parakeet", StringComparison.OrdinalIgnoreCase);

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    private async void OnDownloadWords(object? sender, EventArgs e)
    {
        _wordsDownload.Enabled = false;
        try
        {
            var progress = new Progress<string>(t => _wordsStatus.Text = t);
            var path = await VozBridge.Config.PtBrWordsDownloader.EnsureAsync(progress, CancellationToken.None);
            _wordsStatus.Text = "Lista pt-BR pronta: " + path;
        }
        catch (Exception ex)
        {
            _wordsStatus.Text = "Falha ao baixar a lista: " + ex.Message;
            Diagnostics.Log.Error("Download da lista pt-BR falhou", ex);
        }
        finally
        {
            _wordsDownload.Enabled = true;
        }
    }

    private void OnSave(object? sender, EventArgs e)
    {
        var hotkeyText = _hotkeyBox.Text.Trim();
        if (!HotkeySpec.TryParse(hotkeyText, out var spec, out var hotkeyError))
        {
            Warn(hotkeyError ?? "Atalho inválido.");
            return;
        }

        var providerId = _loadedProviderId ?? SelectedProviderId();
        PersistProviderFields(providerId);
        var config = _working.ProviderOrDefault(providerId);
        var transport = ProviderPresets.TransportOf(providerId);

        if (transport == SttTransport.OpenAiBatch)
        {
            if (!Uri.TryCreate(config.BaseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                Warn("Base URL deve ser http:// ou https://");
                return;
            }
        }
        else if (transport == SttTransport.SherpaLocal)
        {
            var modelo = string.IsNullOrWhiteSpace(config.ModelPath)
                ? ProviderPresets.DefaultParakeetModelPath()
                : config.ModelPath;
            if (!SherpaLocalProvider.ValidateModel(modelo, out var erroParakeet))
            {
                Warn($"Pasta Parakeet inválida. {(erroParakeet ?? string.Empty)}\n\n"
                     + "Ela precisa conter parakeet-enc.onnx, parakeet-dec.onnx, parakeet-join.onnx "
                     + "e parakeet-tokens.txt. Use \"Baixar modelo Parakeet\" para obter o modelo.");
                return;
            }
        }
        if (ProviderPresets.RequiresKey(providerId) && !string.IsNullOrWhiteSpace(config.KeyEnv)
            && !KeyEnvRules.IsValidName(config.KeyEnv))
        {
            Warn("Este campo é o NOME da variável (ex.: OPENCODE_API_KEY), não a chave. "
                + "Cole a chave em \"Chave de API (neste PC)\" e clique em Salvar chave — ela fica "
                + "criptografada com DPAPI. Se preferir variável de ambiente, defina-a pelas "
                + "Configurações do Windows (não por linha de comando, que expõe o segredo).");
            return;
        }

        var hotkeyCheck = _testHotkey(spec.Text);
        if (!hotkeyCheck.Ok)
        {
            Warn(hotkeyCheck.Error ?? "Atalho indisponível.");
            return;
        }

        _working.ProviderId = providerId;
        _working.PrimaryHotkey = spec.Text;
        _working.PasteChord = _pasteChord.SelectedItem as string ?? "Ctrl+V";
        _working.EndpointingMs = (int)_endpointing.Value;
        _working.SpeechThreshold = (int)_threshold.Value;
        _working.UseSileroVad = _useVad.Checked;
        _working.VadThreshold = (float)_vadThreshold.Value;
        _working.Terms = _termList.Items.Cast<string>().ToList();
        _working.AutoApplySuggestions = _autoApply.Checked;
        _working.EnableTechPack = _techPack.Checked;
        _working.FixedTargetWindow = _janelaFixa.Checked;
        _working.Corrections = ReadCorrections();
        _working.Normalize();

        DialogResult = DialogResult.OK;
        Close();
    }

    private void EscolherPastaDoModelo()
    {
        var atual = _voskPath.Text.Trim();
        using var dialog = new FolderBrowserDialog
        {
            Description = "Selecione a pasta de um modelo Parakeet "
                        + "(parakeet-enc.onnx, parakeet-dec.onnx, parakeet-join.onnx, parakeet-tokens.txt)",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            SelectedPath = Directory.Exists(atual)
                ? atual
                : Directory.Exists(AppPaths.ModelsDir) ? AppPaths.ModelsDir : "",
        };

        if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            _voskPath.Text = dialog.SelectedPath;
        }
    }

    private void SaveApiKey()
    {
        var keyEnv = _keyEnv.Text.Trim();
        if (keyEnv.Length == 0)
        {
            _keyStatus.Text = "Informe o nome da variável da chave antes de salvar.";
            return;
        }

        if (string.IsNullOrWhiteSpace(_apiKey.Text))
        {
            _keyStatus.Text = "Digite a chave antes de salvar.";
            return;
        }

        try
        {
            ApiKeyStore.Save(keyEnv, _apiKey.Text);
            _apiKey.Text = "";
            _keyStatus.Text = $"Chave salva neste PC, criptografada para o seu usuário ({keyEnv}).";
            Diagnostics.Log.Info($"Chave de API salva para {keyEnv} (DPAPI, usuário atual).");
        }
        catch (Exception ex)
        {
            _keyStatus.Text = $"Falha ao salvar a chave: {ex.Message}";
            Diagnostics.Log.Error("Falha ao salvar a chave de API", ex);
        }
    }

    private void RemoveApiKey()
    {
        var keyEnv = _keyEnv.Text.Trim();
        try
        {
            ApiKeyStore.Remove(keyEnv);
            _keyStatus.Text = $"Chave removida para {keyEnv}.";
        }
        catch (Exception ex)
        {
            _keyStatus.Text = $"Falha ao remover: {ex.Message}";
        }
    }

    /// <summary>
    /// Insere as regras de <see cref="TechLexicon"/> na grade, sem duplicar as já existentes.
    /// O usuário pode editar/remover depois — nada é aplicado sem passar por Salvar.
    /// </summary>
    private void AdicionarPacoteTecnico()
    {
        var existentes = new HashSet<string>(
            _correctionsGrid.Rows.Cast<DataGridViewRow>()
                .Select(r => (r.Cells[0].Value as string ?? "").Trim())
                .Where(v => v.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        var adicionadas = 0;
        foreach (var regra in TechLexicon.KnownMisrecognitions)
        {
            if (existentes.Add(regra.From))
            {
                _correctionsGrid.Rows.Add(regra.From, regra.To);
                adicionadas++;
            }
        }

        // As regras viram a fonte da verdade: desliga o automático para não aplicar duas vezes e
        // para que remover uma linha da grade realmente a desative.
        _techPack.Checked = false;

        _wordsStatus.Text = adicionadas > 0
            ? $"{adicionadas} regra(s) copiada(s) para a lista e pacote automático desligado. Clique em Salvar."
            : "Todas as regras já estão na lista; pacote automático desligado. Clique em Salvar.";
    }

    private List<CorrectionRule> ReadCorrections()
    {
        var rules = new List<CorrectionRule>();
        foreach (DataGridViewRow row in _correctionsGrid.Rows)
        {
            if (row.IsNewRow)
            {
                continue;
            }

            var from = (row.Cells["From"].Value as string)?.Trim() ?? "";
            var to = (row.Cells["To"].Value as string)?.Trim() ?? "";
            if (from.Length == 0)
            {
                continue;
            }

            rules.Add(new CorrectionRule { From = from, To = to });
        }

        return rules;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_capturingHotkey)
        {
            return base.ProcessCmdKey(ref msg, keyData);
        }

        var key = keyData & Keys.KeyCode;
        if (key == Keys.Escape)
        {
            _capturingHotkey = false;
            _hotkeyBox.Text = _working.PrimaryHotkey;
            return true;
        }

        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
        {
            return true;
        }

        var parts = new List<string>();
        if (keyData.HasFlag(Keys.Control))
        {
            parts.Add("Ctrl");
        }

        if (keyData.HasFlag(Keys.Alt))
        {
            parts.Add("Alt");
        }

        if (keyData.HasFlag(Keys.Shift))
        {
            parts.Add("Shift");
        }

        var name = key switch
        {
            >= Keys.F1 and <= Keys.F24 => "F" + (key - Keys.F1 + 1),
            >= Keys.A and <= Keys.Z => key.ToString(),
            >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
            Keys.Space => "Space",
            _ => "",
        };

        if (name.Length == 0)
        {
            return true;
        }

        parts.Add(name);
        _hotkeyBox.Text = string.Join("+", parts);
        _capturingHotkey = false;
        return true;
    }

    private void Warn(string message) =>
        MessageBox.Show(this, message, "VozBridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private sealed record ProviderItem(ProviderPreset Preset)
    {
        public override string ToString() => Preset.DisplayName;
    }
}
