namespace VozBridge.Ui;

/// <summary>Diálogo de uma linha (usado para digitar a grafia correta de uma palavra).</summary>
public static class TextPrompt
{
    public static string? Ask(string titulo, string rotulo, string valorInicial = "", string? dica = null)
    {
        using var form = new Form
        {
            Text = titulo,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(470, 160),
            Padding = new Padding(14),
            AutoScaleMode = AutoScaleMode.Dpi,
        };

        var label = new Label { Text = rotulo, AutoSize = true, Left = 10, Top = 8 };
        var box = new TextBox { Text = valorInicial, Left = 10, Top = 34, Width = 440 };
        var hint = new Label
        {
            Text = dica ?? string.Empty,
            AutoSize = true,
            Left = 10,
            Top = 68,
            MaximumSize = new Size(440, 0),
            ForeColor = SystemColors.GrayText,
        };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 290, Top = 108, Width = 75 };
        var cancelar = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Left = 375, Top = 108, Width = 75 };

        form.Controls.AddRange(new Control[] { label, box, hint, ok, cancelar });
        form.AcceptButton = ok;
        form.CancelButton = cancelar;
        box.SelectAll();

        return form.ShowDialog() == DialogResult.OK ? box.Text.Trim() : null;
    }
}
