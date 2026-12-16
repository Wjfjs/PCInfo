namespace PCInfo.App
{
    // 이름, 슬라이더, 현재 값을 한 줄로 보여준다. 값은 정수 퍼센트다.
    internal sealed class SliderRow : TableLayoutPanel
    {
        private readonly TrackBar bar;
        private readonly Label valueLabel = new()
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight
        };

        // 코드에서 바꿀 때는 ValueChanged를 일으키지 않는다
        private bool updating;

        public event Action<int>? ValueChanged;

        public SliderRow(string caption, int minimum, int maximum)
        {
            Height = 32;
            Margin = new Padding(3, 0, 3, 0);
            BackColor = Theme.Card;
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            ColumnCount = 3;
            RowCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            bar = new TrackBar
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Minimum = minimum,
                Maximum = maximum,
                TickStyle = TickStyle.None,
                LargeChange = 10,
                AccessibleName = caption
            };
            bar.ValueChanged += (s, e) =>
            {
                valueLabel.Text = $"{bar.Value}%";

                if (!updating)
                    ValueChanged?.Invoke(bar.Value);
            };
            valueLabel.Text = $"{bar.Value}%";

            Controls.Add(new Label
            {
                Text = caption,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 0);
            Controls.Add(bar, 1, 0);
            Controls.Add(valueLabel, 2, 0);
        }

        public void SetValue(double ratio)
        {
            updating = true;
            bar.Value = Math.Clamp(
                (int)Math.Round(ratio * 100), bar.Minimum, bar.Maximum);
            updating = false;
        }
    }
}
