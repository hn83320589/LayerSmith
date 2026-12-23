using LayerSmith.App.Rendering;

namespace LayerSmith.App.Views;

/// <summary>建立外觀一致的控制項。</summary>
internal static class Ui
{
    public static readonly Font Body = new("Microsoft JhengHei UI", 10f);
    public static readonly Font Heading = new("Microsoft JhengHei UI", 11.5f, FontStyle.Bold);

    public static Label Title(string text) => new() { Text = text, Font = Heading, AutoSize = true, Margin = new Padding(3, 12, 3, 4) };

    public static Label Note(string text = "") => new() { Text = text, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(3, 2, 3, 6) };

    public static Button Action(string text, Action click, bool primary = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(3),
            FlatStyle = primary ? FlatStyle.Flat : FlatStyle.System,
        };
        if (primary)
        {
            (button.BackColor, button.ForeColor, button.Font) = (Theme.Accent, Color.White, new Font(Body, FontStyle.Bold));
            button.FlatAppearance.BorderSize = 0;
            button.EnabledChanged += (_, _) => button.BackColor = button.Enabled ? Theme.Accent : Color.FromArgb(200, 204, 202);
        }

        button.Click += (_, _) => click();
        return button;
    }

    public static ComboBox Choice(string accessibleName, int width) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = width, AccessibleName = accessibleName, Anchor = AnchorStyles.Left, Margin = new Padding(3),
    };

    /// <summary>由左至右、會自動換行的一列。</summary>
    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        row.Controls.AddRange(controls);
        return row;
    }

    /// <summary>由上到下排列；stretch 指定的那一列填滿剩餘高度。</summary>
    public static TableLayoutPanel Stack(Control? stretch, params Control[] controls)
    {
        var stack = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 10) };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var control in controls)
        {
            stack.RowStyles.Add(control == stretch ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(control);
        }

        return stack;
    }

    /// <summary>更換選項但不觸發選取事件。</summary>
    public static void Fill(ComboBox box, IReadOnlyList<string> items, int selected, ref bool updating)
    {
        updating = true;
        box.BeginUpdate();
        box.Items.Clear();
        box.Items.AddRange([.. items]);
        box.SelectedIndex = items.Count > 0 ? selected : -1;
        box.EndUpdate();
        updating = false;
    }
}
