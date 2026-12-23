using LayerSmith.App.Rendering;

namespace LayerSmith.App.Views;

internal enum MessageTone
{
    Ok,
    Info,
    Warning,
    Error,
}

/// <summary>長文字會自動換行的訊息清單，每列前有狀態符號。</summary>
internal sealed class MessageList : ListBox
{
    private const int Gap = 6;

    public MessageList()
    {
        DrawMode = DrawMode.OwnerDrawVariable;
        IntegralHeight = false;
        BorderStyle = BorderStyle.FixedSingle;
        Dock = DockStyle.Fill;
        SelectedIndexChanged += (_, _) =>
        {
            if (SelectedIndex >= 0)
            {
                Chosen?.Invoke(SelectedIndex);
            }
        };
    }

    public event Action<int>? Chosen;

    public void Show(IEnumerable<(MessageTone Tone, string Text)> messages)
    {
        BeginUpdate();
        Items.Clear();
        Items.AddRange([.. messages.Select(m => new Message(m.Tone, m.Text))]);
        EndUpdate();
    }

    protected override void OnMeasureItem(MeasureItemEventArgs e)
    {
        if (e.Index >= 0)
        {
            int width = Math.Max(20, ClientSize.Width - SymbolWidth - 2 * Gap);
            int height = TextRenderer.MeasureText(((Message)Items[e.Index]).Text, Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
            e.ItemHeight = Math.Min(255, height + 2 * Gap); // ListBox 的列高上限為 255。
        }
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0)
        {
            return;
        }

        var message = (Message)Items[e.Index];
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        using (var back = new SolidBrush(selected ? Color.FromArgb(214, 232, 240) : BackColor))
        {
            e.Graphics.FillRectangle(back, e.Bounds);
        }

        var (symbol, color) = message.Tone switch
        {
            MessageTone.Ok => ("✔", Theme.Ok),
            MessageTone.Info => ("ℹ", Theme.Accent),
            MessageTone.Warning => ("▲", Theme.Warning),
            _ => ("✖", Theme.Error),
        };
        var area = Rectangle.Inflate(e.Bounds, 0, -Gap);
        TextRenderer.DrawText(e.Graphics, symbol, Font, area with { X = Gap, Width = SymbolWidth }, color, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(
            e.Graphics, message.Text, Font, area with { X = Gap + SymbolWidth, Width = ClientSize.Width - SymbolWidth - 2 * Gap },
            ForeColor, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        e.DrawFocusRectangle();
    }

    /// <summary>寬度改變會影響換行，需要重新計算每列高度。</summary>
    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        if (IsHandleCreated && Items.Count > 0)
        {
            RefreshItems();
        }
    }

    private int SymbolWidth => FontHeight + 4;

    private sealed record Message(MessageTone Tone, string Text)
    {
        public override string ToString() => Text; // 供螢幕閱讀器朗讀。
    }
}
