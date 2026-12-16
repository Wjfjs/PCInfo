using PCInfo.Core.Settings;

namespace PCInfo.App
{
    // 무선 기기의 이름을 입력받는 작은 창. 비우면 원래 이름으로 돌아간다.
    internal sealed class RenameDialog : Form
    {
        private readonly TextBox nameBox = new()
        {
            MaxLength = KnownDevice.MaxAliasLength,
            AccessibleName = "새 이름",
            Width = 320,
            Margin = new Padding(3, 6, 3, 10)
        };

        public RenameDialog(KnownDevice device)
        {
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "기기 이름 변경";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.Body;

            nameBox.Text = device.Alias ?? device.Name;
            nameBox.PlaceholderText = device.Name;

            var ok = new Button
            {
                Text = "확인", AutoSize = true, DialogResult = DialogResult.OK
            };
            var cancel = new Button
            {
                Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel
            };
            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                Anchor = AnchorStyles.Right,
                Margin = Padding.Empty
            };
            buttons.Controls.AddRange([cancel, ok]);

            var layout = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Padding = new Padding(14)
            };
            layout.Controls.Add(new Label
            {
                Text = $"'{device.Name}'을(를) 표시할 이름입니다.\n" +
                    "비우면 원래 이름으로 돌아갑니다.",
                AutoSize = true,
                UseMnemonic = false
            });
            layout.Controls.Add(nameBox);
            layout.Controls.Add(buttons);
            Controls.Add(layout);

            AcceptButton = ok;
            CancelButton = cancel;
            Shown += (s, e) =>
            {
                nameBox.Focus();
                nameBox.SelectAll();
            };
        }

        public string NewName => nameBox.Text;
    }
}
