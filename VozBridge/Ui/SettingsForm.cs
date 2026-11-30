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

    private readonly ComboBox _providerCombo = new();
    private readonly TextBox _baseUrl = new();
    private readonly ComboBox _model = new();
    private readonly Button _listModels = new() { Text = "Listar…", AutoSize = true };
    private readonly Label _modelStatus = new();
    private readonly TextBox _keyEnv = new();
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
        AddRow(table, "Emergência (fixo)", new Label
        {
            Text = AppSettings.EmergencyHotkey,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(0, 6, 0, 0),
        });

        _pasteChord.DropDownStyle = ComboBoxStyle.DropDownList;
        _pasteChord.Items.AddRange(new object[] { "Ctrl+V", "Ctrl+Shift+V" });
        _pasteChord.Width = 160;
        AddRow(table, "Tecla de colagem", _pasteChord);

        _endpointing.Minimum = AppSettings.MinEndpointingMs;
        _endpointing.Maximum = AppSettings.MaxEndpointingMs;
        _endpointing.Increment = 50;
        _endpointing.Width = 100;
        AddRow(table, "Pausa que encerra a frase (ms)", _endpointing);

        _threshold.Minimum = AppSettings.MinSpeechThreshold;
        _threshold.Maximum = AppSettings.MaxSpeechThreshold;
        _threshold.Increment = 50;
        _threshold.Width = 100;
        AddRow(table, "Limiar de fala (RMS)", _threshold);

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

        _model.DropDownStyle = ComboBoxStyle.DropDown;
        _model.Width = 300;
        var modelRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        modelRow.Controls.Add(_model);
        modelRow.Controls.Add(_listModels);
        AddRow(table, "Modelo", modelRow);
        _listModels.Click += OnListModels;

        _modelStatus.AutoSize = true;
        _modelStatus.ForeColor = SystemColors.GrayText;
        AddRow(table, "", _modelStatus);

        _keyEnv.Width = 380;
        AddRow(table, "Variável da chave", _keyEnv);

        _language.Width = 120;
        AddRow(table, "Idioma", _language);

        _sendPrompt.Text = "Enviar prompt/vocabulário";
        _sendPrompt.Enabled = true;
        _sendPrompt.AutoSize = true;
        AddRow(table, "", _sendPrompt);

        var voskRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        _voskPath.Width = 300;
        _voskDownload.Text = "Baixar modelo Vosk pt-BR (32 MB)";
        _voskDownload.AutoSize = true;
        _voskDownload.Click += OnDownloadModel;
        voskRow.Controls.Add(_voskPath);
        voskRow.Controls.Add(_voskDownload);
        AddRow(table, "Modelo Vosk", voskRow);

        _voskStatus.AutoSize = true;
        _voskStatus.ForeColor = SystemColors.GrayText;
        AddRow(table, "", _voskStatus);

        page.Controls.Add(table);
        return page;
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

        page.Controls.Add(layout);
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

        var hint = new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Text = "Aplicado apenas em palavras inteiras, sem diferenciar maiúsculas/minúsculas.",
        };
        layout.Controls.Add(hint, 0, 1);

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
            AutoScroll = true,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    private static void AddRow(TableLayoutPanel table, string label, Control control)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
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

        control.Anchor = AnchorStyles.Left;
        table.Controls.Add(control, 1, row);
    }

    private void LoadSettingsIntoControls()
    {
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

        _correctionsGrid.Rows.Clear();
        foreach (var rule in _working.Corrections)
        {
            _correctionsGrid.Rows.Add(rule.From, rule.To);
        }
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
        _loadingProvider = true;
        _baseUrl.Text = config.BaseUrl;
        _model.Text = config.Model;
        _keyEnv.Text = config.KeyEnv;
        _language.Text = config.Language;
        _sendPrompt.Checked = config.SendPrompt;
        _voskPath.Text = string.IsNullOrWhiteSpace(config.ModelPath)
            ? ProviderPresets.DefaultVoskModelPath()
            : config.ModelPath;
        _voskPath.Enabled = item.Preset.Transport == SttTransport.VoskLocal;
        _voskDownload.Enabled = item.Preset.Transport == SttTransport.VoskLocal;
        var transport = item.Preset.Transport;
        var isVosk = transport == SttTransport.VoskLocal;
        _voskStatus.Text = isVosk ? "O modelo é baixado uma vez e usado offline." : "";
        _baseUrl.Enabled = !isVosk;
        _model.Enabled = !isVosk;
        _keyEnv.Enabled = !isVosk;
        _language.Enabled = !isVosk;
        _sendPrompt.Enabled = !isVosk;
        _listModels.Enabled = transport == SttTransport.OpenAiBatch;
        _termsHint.Text = isVosk
            ? "Vosk local NÃO usa vocabulário (o modelo é estático e não aprende seu jeito de "
              + "falar). Para corrigir erros recorrentes, use a aba Correções (De → Para)."
            : "Neste provedor o vocabulário é enviado para enviesar o reconhecimento "
              + "(keyterm/prompt). Correções continuam valendo para todos os provedores.";
        _modelStatus.Text = isVosk
            ? "Vosk é offline: não usa nome de modelo nem chave de API."
            : transport == SttTransport.OpenAiBatch
                ? "Use o botão Listar… para ver os modelos que o provedor expõe."
                : "xAI streaming usa o modelo de transcrição do preset (ex.: grok-voice-transcribe-2.0).";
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
        if (ProviderPresets.TransportOf(providerId) == SttTransport.VoskLocal)
        {
            // Caminho do modelo só existe para o Vosk; não contaminar os outros presets.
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
            var path = await VoskModelDownloader.EnsureModelAsync(modelsDir, progress, CancellationToken.None);
            _voskPath.Text = path;
            _voskStatus.Text = $"Modelo pronto: {path}";
        }
        catch (Exception ex)
        {
            _voskStatus.Text = $"Falha ao baixar o modelo: {ex.Message}";
            Diagnostics.Log.Error("Download do modelo Vosk falhou", ex);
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

            // O catálogo oficial aceita filtro por modalidade: devolve exatamente os modelos de
            // transcrição (30 no OpenRouter). Sem o filtro, /models lista 469 LLMs e nenhum STT.
            var url = $"{baseUrl.TrimEnd('/')}/models?output_modalities=transcription";
            var response = await http.GetAsync(url);
            var body = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode)
            {
                var filtered = ParseModelIds(body);
                if (filtered.Count == 0)
                {
                    // provedor sem suporte ao filtro: cai no catálogo completo
                    response.Dispose();
                    url = $"{baseUrl.TrimEnd('/')}/models";
                    response = await http.GetAsync(url);
                    body = await response.Content.ReadAsStringAsync();
                }
                else
                {
                    response.Dispose();
                    var ordered = filtered.Distinct().OrderBy(i => i).ToList();
                    _model.Items.Clear();
                    foreach (var id in ordered)
                    {
                        _model.Items.Add(id);
                    }

                    if (string.IsNullOrWhiteSpace(_model.Text))
                    {
                        _model.Text = ordered[0];
                    }

                    _modelStatus.Text = $"{ordered.Count} modelo(s) de transcrição listados pelo "
                        + "provedor. Escolha na lista ou digite outro nome.";
                    return;
                }
            }
            if (!response.IsSuccessStatusCode)
            {
                _modelStatus.Text = $"{(int)response.StatusCode} ao listar: {Truncate(body, 160)}";
                return;
            }

            var ids = ParseModelIds(body);

            ids = ids.Where(i => i.Length > 0).Distinct().OrderBy(i => i).ToList();
            if (ids.Count == 0)
            {
                _modelStatus.Text = "O provedor não retornou modelos; digite o nome manualmente.";
                return;
            }

            // Modelos de fala primeiro: catálogos como o do OpenRouter NÃO listam os modelos de
            // transcrição, então o nome do preset continua sendo o caminho normal.
            // Só modelos de fala entram na lista: um id de chat aqui quebraria a rota
            // /audio/transcriptions (400 "does not exist").
            var speech = ids.Where(IsSpeechModel).ToList();
            _model.Items.Clear();

            if (speech.Count == 0)
            {
                _modelStatus.Text = $"{ids.Count} modelo(s) no catálogo, nenhum de transcrição — "
                    + "mantenha o modelo do preset (ex.: x-ai/grok-stt-2.0).";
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

            _modelStatus.Text = $"{speech.Count} modelo(s) de transcrição (entre {ids.Count} do "
                + "catálogo). Escolha na lista ou digite outro nome.";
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

        if (transport == SttTransport.XaiStreaming)
        {
            if (!Uri.TryCreate(config.BaseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "wss" && uri.Scheme != "ws"))
            {
                Warn("Base URL do xAI deve começar com wss://");
                return;
            }
        }
        else if (transport == SttTransport.OpenAiBatch)
        {
            if (!Uri.TryCreate(config.BaseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                Warn("Base URL deve ser http:// ou https://");
                return;
            }
        }
        else
        {
            var modelPath = string.IsNullOrWhiteSpace(config.ModelPath)
                ? ProviderPresets.DefaultVoskModelPath()
                : config.ModelPath;
            if (!VoskLocalProvider.ValidateModel(modelPath, out var modelError))
            {
                Warn(modelError ?? "Modelo Vosk inválido.");
                return;
            }

            config.ModelPath = modelPath;
        }

        if (ProviderPresets.RequiresKey(providerId) && !string.IsNullOrWhiteSpace(config.KeyEnv)
            && !KeyEnvRules.IsValidName(config.KeyEnv))
        {
            Warn("No campo \"Variável da chave\" vai o NOME da variável de ambiente "
                + "(ex.: OPENCODE_API_KEY), nunca a chave. A chave em si se define com "
                + "setx OPENCODE_API_KEY \"...\" e não deve ser colada na tela.");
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
        _working.Terms = _termList.Items.Cast<string>().ToList();
        _working.Corrections = ReadCorrections();
        _working.Normalize();

        DialogResult = DialogResult.OK;
        Close();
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
