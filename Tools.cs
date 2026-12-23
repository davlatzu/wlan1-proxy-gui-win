class TextForm : Form
{
    public TextForm(string title, string text)
    {
        Text = title; Width = 640; Height = 460; StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10), Text = text.Replace("\r", "").Replace("\n", Environment.NewLine) });
    }
}

static class TimerForm
{
    // секунды или 0, если отменено
    public static int Ask()
    {
        using var f = new Form { Text = "Таймер wlan1", Width = 330, Height = 150, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false };
        var n = new NumericUpDown { Left = 14, Top = 16, Width = 80, Minimum = 1, Maximum = 999, Value = 30 };
        var unit = new ComboBox { Left = 104, Top = 16, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
        unit.Items.AddRange(new object[] { "секунд", "минут", "часов", "дней" }); unit.SelectedIndex = 1;
        var ok = new Button { Text = "Запустить", Left = 14, Top = 56, Width = 110, DialogResult = DialogResult.OK };
        f.Controls.AddRange(new Control[] { new Label { Text = "Через сколько выключить wlan1 (интерфейс опустится):", Left = 14, Top = -2, Width = 300 }, n, unit, ok });
        f.AcceptButton = ok;
        while (f.ShowDialog() == DialogResult.OK)
        {
            long sec = (long)n.Value * new[] { 1L, 60, 3600, 86400 }[unit.SelectedIndex];
            if (sec >= 10 && sec <= 365L * 86400) return (int)sec;
            MessageBox.Show("Допустимо от 10 секунд до 365 дней");
        }
        return 0;
    }
}
