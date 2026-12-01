using VozBridge.Config;
using VozBridge.Stt;

namespace VozBridge.Ui;

/// <summary>
/// Primeira execução: o usuário leigo não deveria precisar saber o que é chave de API.
/// Explica os três passos e baixa o modelo local (640 MB) com um clique.
/// </summary>
public sealed class FirstRunForm : Form
{
    private readonly Button _download = new() { Text = "Baixar modelo agora (640 MB)", AutoSize = true };
    private readonly Button _later = new() { Text = "Depois", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Label _status = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly ProgressBar _bar = new() { Style = ProgressBarStyle.Marquee, Width = 360, Visible = false };
    private readonly string _modelDir;
    private bool _baixando;

    public bool ModeloBaixado { get; private set; }

    public FirstRunForm(string modelDir)
    {
        _modelDir = modelDir;

        Text = "VozBridge — primeira execução";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 320);
        Padding = new Padding(16);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            AutoSize = true,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(new Label
        {
            Text = "Bem-vindo ao VozBridge",
            Font = new Font(Font.FontFamily, 14F, FontStyle.Bold),
            AutoSize = true,
        });
        layout.Controls.Add(new Label
        {
            Text = "Fale e o texto aparece no campo em foco — sem Enter e sem gravar áudio em disco.",
            AutoSize = true,
            MaximumSize = new Size(460, 0),
        });
        layout.Controls.Add(new Label
        {
            Text = "1. Baixe o reconhecedor offline (640 MB, uma única vez).\n"
                 + "2. Abra o Notepad e aperte F9.\n"
                 + "3. Fale e pare: o texto é colado.",
            AutoSize = true,
            MaximumSize = new Size(460, 0),
        });
        layout.Controls.Add(new Label
        {
            Text = "Não é preciso chave de API. Provedores em nuvem existem em Configurações → "
                 + "Provedor, para quem preferir.",
            AutoSize = true,
            MaximumSize = new Size(460, 0),
            ForeColor = SystemColors.GrayText,
        });

        var botoes = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        _download.Click += async (_, _) => await BaixarAsync();
        botoes.Controls.Add(_download);
        botoes.Controls.Add(_later);
        layout.Controls.Add(botoes);
        layout.Controls.Add(_bar);
        layout.Controls.Add(_status);

        Controls.Add(layout);
        CancelButton = _later;
    }

    private async Task BaixarAsync()
    {
        if (_baixando)
        {
            return;
        }

        _baixando = true;
        _download.Enabled = false;
        _bar.Visible = true;
        try
        {
            var progress = new Progress<string>(text => _status.Text = text);
            await ParakeetModelDownloader.EnsureModelAsync(_modelDir, progress, CancellationToken.None);
            ModeloBaixado = true;
            _status.Text = "Modelo pronto. Abra o Notepad, aperte F9 e fale.";
            _bar.Visible = false;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _status.Text = $"Falha no download: {ex.Message}";
            Diagnostics.Log.Error("Download do modelo na primeira execução falhou", ex);
            _bar.Visible = false;
            _download.Enabled = true;
        }
        finally
        {
            _baixando = false;
        }
    }
}
