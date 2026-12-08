using System.Diagnostics;
using System.Reflection;

namespace VozBridge.Ui;

/// <summary>
/// Ajuda consultável (o assistente de primeira execução só aparece uma vez) + "sobre":
/// versão, links e a atribuição obrigatória do modelo (NVIDIA Parakeet, CC-BY-4.0).
/// </summary>
public sealed class HelpForm : Form
{
    public HelpForm()
    {
        Text = "VozBridge — Ajuda";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 560);
        Padding = new Padding(16);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            AutoSize = false,
        };

        layout.Controls.Add(Bloco(
            "Ditar",
            "Aperte F9, fale e pare. O texto é colado no campo que estava em foco — sem Enter e sem "
            + "executar comandos. F9 de novo desliga; Ctrl+Shift+F9 interrompe na hora."));
        layout.Controls.Add(Bloco(
            "Se o texto não aparecer",
            "Se você trocou de janela enquanto falava, o texto fica na fila. Volte à janela de destino "
            + "e ele entra; ou use o menu → \"Colar pendente na janela ativa\"."));
        layout.Controls.Add(Bloco(
            "Melhorar o que ele erra",
            "Configurações → Vocabulário → \"Palavras para revisar\": o que o reconhecedor devolveu fora "
            + "do dicionário aparece ali; use \"Corrigir palavra…\" para gravar a grafia certa "
            + "(vira regra em Correções) ou \"Adicionar ao vocabulário\" para nomes e siglas. "
            + "Em Correções você também cria regras à mão: \"Vebup → webhook\"."));
        layout.Controls.Add(Bloco(
            "Privacidade",
            "Nenhum áudio é gravado em disco. No modo local (padrão) o áudio não sai do computador. "
            + "Se você configurar um provedor em nuvem, o áudio da frase vai para esse provedor."));
        layout.Controls.Add(Bloco(
            "Versão e créditos",
            $"VozBridge {Versao()} — reconhecimento por NVIDIA Parakeet TDT 0.6B v3 (CC-BY-4.0) "
            + "via sherpa-onnx. Código: github.com/Jr-Web-Development/voz-bridge"));
        layout.Controls.Add(Link("Manual completo (passo a passo e cada campo)",
            "https://jr-web-development.github.io/voz-bridge/manual.html"));
        layout.Controls.Add(Link("Política de privacidade",
            "https://jr-web-development.github.io/voz-bridge/politica-de-privacidade.html"));
        layout.Controls.Add(Link("Repositório e suporte", "https://github.com/Jr-Web-Development/voz-bridge/issues"));

        var botoes = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft };
        var fechar = new Button { Text = "Fechar", DialogResult = DialogResult.OK, AutoSize = true };
        botoes.Controls.Add(fechar);
        Controls.Add(layout);
        Controls.Add(botoes);
        AcceptButton = fechar;
        CancelButton = fechar;
    }

    public static string Versao() =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v
            ? $"{v.Major}.{v.Minor}.{v.Build}"
            : "1.0";

    private static Control Bloco(string titulo, string texto)
    {
        var painel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        painel.Controls.Add(new Label
        {
            Text = titulo,
            AutoSize = true,
            Font = new Font(new Font("Segoe UI", 10F).FontFamily, 10.5F, FontStyle.Bold),
        });
        painel.Controls.Add(new Label
        {
            Text = texto,
            AutoSize = true,
            MaximumSize = new Size(580, 0),
            Margin = new Padding(0, 2, 0, 10),
        });
        return painel;
    }

    private static Control Link(string texto, string url)
    {
        var link = new LinkLabel { Text = texto, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        link.LinkClicked += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Diagnostics.Log.Error($"Falha ao abrir {url}", ex);
            }
        };
        return link;
    }
}
