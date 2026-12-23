using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Agent.Prompt;

public sealed class PromptForm : Form
{
    private static readonly Color Accent = Color.FromArgb(37, 99, 235);
    private static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
    private static readonly Color AccentSoft = Color.FromArgb(239, 246, 255);
    private static readonly Color Ink = Color.FromArgb(17, 24, 39);
    private static readonly Color Muted = Color.FromArgb(107, 114, 128);
    private static readonly Color Line = Color.FromArgb(209, 213, 219);
    private static readonly Color Surface = Color.FromArgb(249, 250, 251);
    private static readonly Color Danger = Color.FromArgb(220, 38, 38);
    private static readonly Color Success = Color.FromArgb(22, 163, 74);
    private const string GlyphFontName = "Segoe MDL2 Assets"; // icon font shipped with Windows 10/11
    private const string UnlockText = "Mở khóa file";

    private readonly Font _checkFont = new(GlyphFontName, 8.5f);
    private readonly Font _badgeFont = new(GlyphFontName, 16f);
    private readonly Font _tagFont = new("Segoe UI", 8.25f);
    private readonly Label _count = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f), ForeColor = Ink, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
    // AutoCheck is off: a click selects all unless everything is already selected (also from the mixed state).
    private readonly CheckBox _selectAll = new() { Text = "Chọn tất cả", AutoSize = true, AutoCheck = false, ForeColor = Ink, Anchor = AnchorStyles.Right, Margin = Padding.Empty, Cursor = Cursors.Hand };
    private readonly HashSet<string> _checked = new();
    private readonly ListBox _files = new() { BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, Dock = DockStyle.Fill, BackColor = Surface };
    private readonly TextBox _password = new() { PlaceholderText = "Nhập mật khẩu IT cấp cho máy này", UseSystemPasswordChar = true, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 11f), BackColor = Color.White, Dock = DockStyle.Fill };
    private readonly Panel _passwordBox;
    private readonly Button _unlock = new() { Text = UnlockText, Height = 42, Anchor = AnchorStyles.Left | AnchorStyles.Right, FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 10.5f), Cursor = Cursors.Hand, Margin = new Padding(0, 12, 0, 0) };
    private readonly Label _message = new() { AutoSize = false, AutoEllipsis = true, Height = 24, Anchor = AnchorStyles.Left | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0, 6, 0, 0) };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };
    private readonly FileSystemWatcher? _pendingWatcher;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _baseUrl;
    private readonly string _agentKey;
    private List<QuarantineItem> _items = new();
    private bool _loaded;

    public PromptForm()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Text = "TIC IT Resource";
        Font = new Font("Segoe UI", 9.75f);
        BackColor = Color.White;
        ClientSize = new Size(440, 620);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        ShowIcon = false;

        var cfgPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        using var doc = JsonDocument.Parse(File.Exists(cfgPath) ? File.ReadAllText(cfgPath) : "{}");
        _baseUrl = doc.RootElement.TryGetProperty("Agent", out var agent) && agent.TryGetProperty("ApiBaseUrl", out var url) ? (url.GetString() ?? "").TrimEnd('/') : "";
        _agentKey = agent.ValueKind == JsonValueKind.Object && agent.TryGetProperty("EnrollmentKey", out var key) ? key.GetString() ?? "" : "";
        if (!string.IsNullOrWhiteSpace(_agentKey)) _http.DefaultRequestHeaders.Add("X-Agent-Key", _agentKey);

        _files.ItemHeight = LogicalToDeviceUnits(50);
        _files.DrawItem += DrawFileItem;
        _files.MouseClick += (_, e) => { var i = _files.IndexFromPoint(e.Location); if (i >= 0) Toggle(i); };
        _files.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space && _files.SelectedIndex >= 0) { Toggle(_files.SelectedIndex); e.Handled = true; } };
        _selectAll.Click += (_, _) => SetAll(_checked.Count < _items.Count);
        _unlock.FlatAppearance.BorderSize = 0;
        _unlock.FlatAppearance.MouseOverBackColor = AccentHover;
        AcceptButton = _unlock;

        _passwordBox = Bordered(Color.White, () => _password.Focused ? Accent : Line);
        _passwordBox.Height = 44;
        _passwordBox.Padding = new Padding(12, 11, 12, 8);
        _passwordBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _passwordBox.Margin = Padding.Empty;
        _passwordBox.Controls.Add(_password);
        _passwordBox.Click += (_, _) => _password.Focus();
        _password.GotFocus += (_, _) => _passwordBox.Invalidate();
        _password.LostFocus += (_, _) => _passwordBox.Invalidate();

        var list = Bordered(Surface, () => Line);
        list.Dock = DockStyle.Fill;
        list.Padding = new Padding(1);
        list.Margin = Padding.Empty;
        list.Controls.Add(_files);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 20, 24, 16), ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(layout, BuildHeader(), SizeType.AutoSize);
        AddRow(layout, new Label { Text = "Liên hệ IT để được cấp mật khẩu cho máy này. Chọn file cần mở rồi nhập mật khẩu, file sẽ tự trả về thư mục cũ.", ForeColor = Muted, AutoSize = true, MaximumSize = new Size(392, 0), Margin = new Padding(0, 14, 0, 0) }, SizeType.AutoSize);
        var countRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 12, 0, 6) };
        countRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        countRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        countRow.Controls.Add(_count, 0, 0);
        countRow.Controls.Add(_selectAll, 1, 0);
        AddRow(layout, countRow, SizeType.AutoSize);
        AddRow(layout, list, SizeType.Percent);
        AddRow(layout, new Label { Text = "Mật khẩu IT", AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f), ForeColor = Ink, Margin = new Padding(0, 16, 0, 6) }, SizeType.AutoSize);
        AddRow(layout, _passwordBox, SizeType.AutoSize);
        AddRow(layout, _unlock, SizeType.AutoSize);
        AddRow(layout, _message, SizeType.AutoSize);
        AddRow(layout, new Label { Text = "Mật khẩu do IT cấp  ·  Dùng 1 lần, hiệu lực 5 giờ", ForeColor = Muted, Font = new Font("Segoe UI", 8.75f), AutoSize = false, Height = 22, Anchor = AnchorStyles.Left | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0, 2, 0, 0) }, SizeType.AutoSize);
        Controls.Add(layout);

        // React as soon as the agent writes pending.json, so the popup appears right after a download is held.
        // The timer stays as a fallback in case a watcher event is missed.
        var pendingDir = Path.GetDirectoryName(PendingStore.PendingFile)!;
        if (Directory.Exists(pendingDir))
        {
            _pendingWatcher = new FileSystemWatcher(pendingDir, Path.GetFileName(PendingStore.PendingFile)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size, SynchronizingObject = this };
            _pendingWatcher.Changed += (_, _) => LoadPending();
            _pendingWatcher.Created += (_, _) => LoadPending();
            _pendingWatcher.Renamed += (_, _) => LoadPending();
        }

        _unlock.Click += async (_, _) => await UnlockAsync();
        _timer.Tick += (_, _) => LoadPending();
        Load += (_, _) =>
        {
            LoadPending();
            _timer.Start();
            if (_pendingWatcher != null) _pendingWatcher.EnableRaisingEvents = true;
        };
    }

    private Control BuildHeader()
    {
        var header = new Panel { Height = 50, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty };
        var badge = new Panel { Size = new Size(44, 44), Location = new Point(0, 2) };
        badge.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(AccentSoft);
            e.Graphics.FillEllipse(fill, 0, 0, badge.Width - 1, badge.Height - 1);
            TextRenderer.DrawText(e.Graphics, "\uE72E", _badgeFont, badge.ClientRectangle, Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        header.Controls.Add(badge);
        header.Controls.Add(new Label { Text = "File tải xuống đang bị giữ", AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Ink, Location = new Point(56, 1) });
        header.Controls.Add(new Label { Text = "TIC IT Resource Agent", AutoSize = true, ForeColor = Muted, Font = new Font("Segoe UI", 9f), Location = new Point(58, 29) });
        return header;
    }

    private static Panel Bordered(Color back, Func<Color> border)
    {
        var panel = new Panel { BackColor = back };
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(border());
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }

    private static void AddRow(TableLayoutPanel layout, Control control, SizeType size)
    {
        layout.RowStyles.Add(size == SizeType.Percent ? new RowStyle(SizeType.Percent, 100) : new RowStyle(size));
        layout.RowCount = layout.RowStyles.Count;
        layout.Controls.Add(control, 0, layout.RowCount - 1);
    }

    private void DrawFileItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _items.Count) return;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var b = e.Bounds;
        using (var bg = new SolidBrush(selected ? AccentSoft : Surface)) e.Graphics.FillRectangle(bg, b);
        if (selected)
        {
            using var bar = new SolidBrush(Accent);
            e.Graphics.FillRectangle(bar, b.X, b.Y, LogicalToDeviceUnits(3), b.Height);
        }
        var pad = LogicalToDeviceUnits(12);
        var gap = LogicalToDeviceUnits(10);
        var item = _items[e.Index];
        // Checkbox: clicking the row (or Space) toggles it; the checked files are the ones unlocked.
        var size = LogicalToDeviceUnits(16);
        var box = new Rectangle(b.X + pad, b.Y + (b.Height - size) / 2, size, size);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = RoundedRect(box, LogicalToDeviceUnits(3)))
        {
            if (_checked.Contains(item.Id))
            {
                using var fill = new SolidBrush(Accent);
                e.Graphics.FillPath(fill, path);
                TextRenderer.DrawText(e.Graphics, "\uE73E", _checkFont, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            else
            {
                using var fill = new SolidBrush(Color.White);
                using var border = new Pen(Muted);
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
            }
        }
        e.Graphics.SmoothingMode = SmoothingMode.Default;
        // Two lines: the file name at full width (copies like "x (2).exe" must stay distinguishable),
        // then size · time held · folder it came from. Every row is pending, as the count label says.
        var nameTop = b.Y + LogicalToDeviceUnits(7);
        var name = Rectangle.FromLTRB(box.Right + gap, nameTop, b.Right - pad, nameTop + LogicalToDeviceUnits(20));
        var meta = Rectangle.FromLTRB(name.Left, name.Bottom, b.Right - pad, b.Bottom - LogicalToDeviceUnits(5));
        TextRenderer.DrawText(e.Graphics, item.FileName, Font, name, Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, Describe(item), _tagFont, meta, Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        using var line = new Pen(Line);
        e.Graphics.DrawLine(line, name.Left, b.Bottom - 1, b.Right - pad, b.Bottom - 1);
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void Toggle(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        var id = _items[index].Id;
        if (!_checked.Remove(id)) _checked.Add(id);
        UpdateSelection();
    }

    private void SetAll(bool on)
    {
        _checked.Clear();
        if (on) _checked.UnionWith(_items.Select(x => x.Id));
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var n = _items.Count(x => _checked.Contains(x.Id));
        _selectAll.CheckState = n == 0 ? CheckState.Unchecked : n == _items.Count ? CheckState.Checked : CheckState.Indeterminate;
        if (_unlock.Enabled) _unlock.Text = n > 0 ? $"Mở khóa {n} file" : UnlockText;
        _files.Invalidate();
    }

    private static string Describe(QuarantineItem item)
    {
        var parts = new List<string>();
        if (item.Size > 0) parts.Add(FormatSize(item.Size));
        if (item.HeldAt is { } at) parts.Add(at.Date == DateTime.Today ? at.ToString("HH:mm") : at.ToString("HH:mm dd/MM"));
        var folder = Path.GetDirectoryName(item.OriginalPath);
        // C:\Users\tam\Downloads -> Downloads: the user knows which profile they are in.
        if (!string.IsNullOrEmpty(folder)) parts.Add(Regex.Replace(folder, @"^[A-Za-z]:\\Users\\[^\\]+\\", ""));
        return string.Join("  ·  ", parts);
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return value.ToString(i == 0 ? "0" : "0.#", CultureInfo.GetCultureInfo("vi-VN")) + " " + units[i];
    }

    private void ShowMessage(string text, Color color)
    {
        _message.ForeColor = color;
        _message.Text = text;
    }

    private void LoadPending()
    {
        var items = PendingStore.Load().Where(x => x.Status == "PENDING").ToList();
        // Only touch the UI when the pending list changed: re-activating every tick stole focus
        // from the user's apps every 3s and reset the list selection. RequestId is compared too
        // because the agent fills it in right after the popup is first shown.
        var unchanged = _loaded && items.Select(x => x.Id + "|" + x.RequestId).SequenceEqual(_items.Select(x => x.Id + "|" + x.RequestId));
        _loaded = true;
        if (unchanged) return;
        var selectedId = _files.SelectedIndex >= 0 && _files.SelectedIndex < _items.Count ? _items[_files.SelectedIndex].Id : null;
        var known = _items.Select(x => x.Id).ToHashSet();
        _items = items;
        // Newly held files start checked, so the usual case is just typing the password.
        foreach (var item in _items) if (!known.Contains(item.Id)) _checked.Add(item.Id);
        _checked.IntersectWith(_items.Select(x => x.Id));
        _files.Items.Clear();
        foreach (var item in _items) _files.Items.Add(item.FileName);
        var keep = _items.FindIndex(x => x.Id == selectedId);
        if (keep >= 0) _files.SelectedIndex = keep;
        _count.Text = $"File đang chờ ({_items.Count})";
        UpdateSelection();
        if (_items.Count == 0)
        {
            Hide();
            ShowInTaskbar = false;
        }
        else
        {
            if (!Visible) _message.Text = "";
            ShowInTaskbar = true;
            if (!Visible) Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }
    }

    private async Task UnlockAsync()
    {
        var selected = _items.Where(x => _checked.Contains(x.Id)).ToList();
        if (selected.Count == 0) { ShowMessage("Chọn ít nhất một file cần mở khóa.", Danger); return; }
        if (selected.Any(x => string.IsNullOrWhiteSpace(x.RequestId))) { ShowMessage("Yêu cầu chưa được gửi lên máy chủ. Kiểm tra kết nối rồi thử lại.", Danger); return; }
        if (string.IsNullOrWhiteSpace(_password.Text)) { ShowMessage("Nhập mật khẩu IT cấp cho máy này.", Danger); _password.Focus(); return; }
        _unlock.Enabled = false;
        _unlock.Text = "Đang kiểm tra...";
        try
        {
            // The one-time password releases exactly the checked files; the rest stay held.
            var payload = JsonSerializer.Serialize(new { password = _password.Text, requestIds = selected.Select(x => x.RequestId) });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync($"{_baseUrl}/agent/file-requests/{selected[0].RequestId}/unlock", content);
            if (!response.IsSuccessStatusCode)
            {
                ShowMessage("Sai mật khẩu, mật khẩu đã dùng hoặc đã hết hạn. Liên hệ IT để được cấp mật khẩu mới.", Danger);
                return;
            }
            _password.Clear();
            var left = _items.Count - selected.Count;
            ShowMessage(left == 0 ? $"Đã mở khóa {selected.Count} file, file sẽ về thư mục cũ sau vài giây." : $"Đã mở khóa {selected.Count} file. {left} file chưa chọn vẫn bị giữ.", Success);
            LoadPending();
        }
        catch (Exception ex) { ShowMessage("Không kết nối được máy chủ: " + ex.Message, Danger); }
        finally
        {
            _unlock.Enabled = true;
            UpdateSelection();
        }
    }
}
