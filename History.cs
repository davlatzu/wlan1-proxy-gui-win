class HistoryForm : Form
{
    public HistoryForm(List<HistRow> rows, string title)
    {
        Text = title; Width = 640; Height = 460; StartPosition = FormStartPosition.CenterScreen;
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
        foreach (var c in new[] { "Время", "Сеть", "Событие", "Сигнал", "Внешний IP" }) grid.Columns.Add(c, c);
        foreach (var h in rows.OrderByDescending(h => h.Time ?? DateTime.MinValue).Take(1000))
            grid.Rows.Add(h.Time?.ToString("dd.MM.yyyy HH:mm:ss") ?? h.Raw, h.Net, h.Event == "connected" ? "подключено" : "отключено", h.Signal, h.Ip);
        if (rows.Count == 0) Text += " — записей нет";
        Controls.Add(grid);
    }
}
