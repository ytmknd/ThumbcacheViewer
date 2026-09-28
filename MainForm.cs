using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Reflection;

namespace ThumbcacheViewer;

internal sealed class MainForm : Form
{
    private readonly TextBox _pathBox = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _userBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
    private readonly Button _browseButton = new() { Text = "参照...", AutoSize = true };
    private readonly Button _loadButton = new() { Text = "読み込み", AutoSize = true };
    private readonly Button _saveSelectedButton = new() { Text = "選択を保存", AutoSize = true };
    private readonly Button _saveAllButton = new() { Text = "すべて保存", AutoSize = true };
    private readonly ComboBox _viewBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly ListBox _databaseList = new() { Dock = DockStyle.Fill };
    private readonly ListView _entryList = new()
    {
        Dock = DockStyle.Fill, VirtualMode = true, MultiSelect = true,
        HideSelection = false, FullRowSelect = true, View = View.LargeIcon
    };
    private readonly PictureBox _preview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
        BackColor = Color.FromArgb(32, 35, 40) };
    private readonly Label _previewInfo = new() { Dock = DockStyle.Fill, AutoSize = false,
        Padding = new Padding(8), Text = "画像を選択してください" };
    private readonly ToolStripStatusLabel _status = new() { Text = "準備完了", Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripProgressBar _progress = new() { Visible = false, Width = 150 };
    private readonly ImageList _images = new() { ImageSize = new Size(96, 96), ColorDepth = ColorDepth.Depth32Bit };
    private readonly ConcurrentQueue<(int Index, ThumbcacheEntry Entry, int Generation)> _thumbnailQueue = new();
    private readonly HashSet<int> _pendingThumbnails = [];
    private readonly HashSet<int> _failedThumbnails = [];
    private readonly Dictionary<int, int> _thumbnailIndexes = [];
    private List<ThumbcacheEntry> _allEntries = [];
    private List<ThumbcacheEntry> _visibleEntries = [];
    private int _thumbnailWorkerRunning;
    private int _generation;
    private int _previewGeneration;
    private bool _busy;

    public MainForm()
    {
        Text = "Thumbcache Viewer";
        using (Stream iconStream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("ThumbcacheViewer.Assets.ThumbcacheViewer.ico")
            ?? throw new InvalidOperationException("Application icon resource is missing."))
        {
            Icon = new Icon(iconStream);
        }
        MinimumSize = new Size(950, 560);
        Size = new Size(1350, 800);
        StartPosition = FormStartPosition.CenterScreen;
        _pathBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Explorer");
        BuildLayout();
        HookEvents();
        foreach (var profile in UserProfileProvider.GetProfiles()) _userBox.Items.Add(profile);
        _userBox.SelectedIndex = _userBox.Items.Cast<UserProfile>().ToList().FindIndex(profile => profile.IsCurrent);
        _images.Images.Add(CreatePlaceholder());
        _entryList.LargeImageList = _images;
        _entryList.SmallImageList = _images;
        _viewBox.Items.AddRange(["サムネイル", "詳細"]);
        _viewBox.SelectedIndex = 0;
        RefreshDatabaseList();
    }

    private void BuildLayout()
    {
        var toolbar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(6), ColumnCount = 9 };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 1; i < 9; i++) toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.Controls.Add(_pathBox, 0, 0);
        toolbar.Controls.Add(new Label { Text = "ユーザー:", AutoSize = true, Anchor = AnchorStyles.None }, 1, 0);
        toolbar.Controls.Add(_userBox, 2, 0);
        toolbar.Controls.Add(_browseButton, 3, 0);
        toolbar.Controls.Add(_loadButton, 4, 0);
        toolbar.Controls.Add(_saveSelectedButton, 5, 0);
        toolbar.Controls.Add(_saveAllButton, 6, 0);
        toolbar.Controls.Add(new Label { Text = "表示:", AutoSize = true, Anchor = AnchorStyles.None }, 7, 0);
        toolbar.Controls.Add(_viewBox, 8, 0);

        var outer = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1300, 700),
            Panel1MinSize = 150, SplitterDistance = 220 };
        var inner = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1050, 700),
            Panel2MinSize = 230, SplitterDistance = 760 };
        outer.Panel2.Controls.Add(inner);
        outer.Panel1.Controls.Add(_databaseList);
        outer.Panel1.Controls.Add(new Label { Dock = DockStyle.Top, Height = 28, Text = "  DB ファイル", TextAlign = ContentAlignment.MiddleLeft });
        inner.Panel1.Controls.Add(_entryList);

        var previewLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
        previewLayout.Controls.Add(_preview, 0, 0);
        previewLayout.Controls.Add(_previewInfo, 0, 1);
        inner.Panel2.Controls.Add(previewLayout);

        _entryList.Columns.Add("DB ファイル名", 180);
        _entryList.Columns.Add("エントリハッシュ", 155);
        _entryList.Columns.Add("形式", 65);
        _entryList.Columns.Add("幅×高さ", 90);
        _entryList.Columns.Add("データサイズ", 95);
        _entryList.Columns.Add("オフセット", 110);
        var menu = new ContextMenuStrip();
        menu.Items.Add("選択を保存", null, (_, _) => _ = SaveAsync(false));
        menu.Items.Add("すべて保存", null, (_, _) => _ = SaveAsync(true));
        _entryList.ContextMenuStrip = menu;

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_status);
        statusStrip.Items.Add(_progress);
        Controls.Add(outer);
        Controls.Add(toolbar);
        Controls.Add(statusStrip);
    }

    private void HookEvents()
    {
        _userBox.SelectedIndexChanged += (_, _) =>
        {
            if (_userBox.SelectedItem is UserProfile profile) _pathBox.Text = profile.ExplorerPath;
        };
        _browseButton.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "thumbcache データベースのフォルダを選択" };
            if (Directory.Exists(_pathBox.Text)) dialog.InitialDirectory = _pathBox.Text;
            if (dialog.ShowDialog(this) == DialogResult.OK) _pathBox.Text = dialog.SelectedPath;
        };
        _loadButton.Click += (_, _) => _ = LoadAsync();
        _saveSelectedButton.Click += (_, _) => _ = SaveAsync(false);
        _saveAllButton.Click += (_, _) => _ = SaveAsync(true);
        _viewBox.SelectedIndexChanged += (_, _) =>
        {
            _entryList.View = _viewBox.SelectedIndex == 0 ? View.LargeIcon : View.Details;
            if (_entryList.View == View.LargeIcon) _entryList.Invalidate();
        };
        _databaseList.SelectedIndexChanged += (_, _) => ApplyFilter();
        _entryList.RetrieveVirtualItem += (_, e) =>
        {
            if (e.ItemIndex < 0 || e.ItemIndex >= _visibleEntries.Count) return;
            var entry = _visibleEntries[e.ItemIndex];
            int imageIndex = _thumbnailIndexes.TryGetValue(e.ItemIndex, out int found) ? found : 0;
            var item = new ListViewItem(_entryList.View == View.Details
                ? entry.DatabaseName : $"{entry.Hash:X16}", imageIndex);
            item.SubItems.Add(entry.Hash.ToString("X16"));
            item.SubItems.Add(entry.FormatName);
            item.SubItems.Add(entry.Width > 0 && entry.Height > 0 ? $"{entry.Width}×{entry.Height}" : "—");
            item.SubItems.Add(entry.DataSize.ToString("N0"));
            item.SubItems.Add($"0x{entry.Offset:X}");
            e.Item = item;
            if (_entryList.View == View.LargeIcon && imageIndex == 0) QueueThumbnail(e.ItemIndex, entry);
        };
        _entryList.SelectedIndexChanged += (_, _) => _ = UpdatePreviewAsync();
        _entryList.DoubleClick += (_, _) => _preview.Focus();
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        string folder = _pathBox.Text.Trim();
        string[] files;
        try { files = ThumbcacheFiles.GetFiles(folder); }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show(this, "フォルダにアクセスできません。管理者として実行してください。", "読み込みエラー",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        catch (DirectoryNotFoundException)
        {
            MessageBox.Show(this, "フォルダが見つかりません。", "読み込みエラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "読み込みエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        SetBusy(true);
        _progress.Visible = true;
        _progress.Maximum = Math.Max(1, files.Length);
        _progress.Value = 0;
        var entries = new List<ThumbcacheEntry>();
        var errors = new List<string>();
        bool accessDenied = false;
        try
        {
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                _status.Text = $"読み込み中: {Path.GetFileName(file)} ({i + 1}/{files.Length})";
                try
                {
                    var parsed = await Task.Run(() => ThumbcacheParser.Parse(file));
                    entries.AddRange(parsed);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
                    if (ex is UnauthorizedAccessException) accessDenied = true;
                }
                _progress.Value = i + 1;
            }
            _allEntries = entries;
            RefreshDatabaseList();
            _status.Text = $"{files.Length} ファイルを確認 / 画像 {entries.Count:N0} 件" +
                (errors.Count > 0 ? $" / 読み込み不可 {errors.Count} 件" : "");
            if (errors.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, errors.Take(20)) +
                    (errors.Count > 20 ? $"{Environment.NewLine}ほか {errors.Count - 20} 件" : "") +
                    (accessDenied ? $"{Environment.NewLine}アクセスが拒否されました。管理者として実行してください。" : ""),
                    "読み込み結果", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally
        {
            _progress.Visible = false;
            SetBusy(false);
        }
    }

    private void RefreshDatabaseList()
    {
        _databaseList.BeginUpdate();
        _databaseList.Items.Clear();
        _databaseList.Items.Add(new DatabaseFilter(null, $"すべて ({_allEntries.Count:N0})"));
        foreach (var group in _allEntries.GroupBy(x => x.DatabasePath).OrderBy(x => Path.GetFileName(x.Key)))
            _databaseList.Items.Add(new DatabaseFilter(group.Key, $"{Path.GetFileName(group.Key)} ({group.Count():N0})"));
        _databaseList.SelectedIndex = 0;
        _databaseList.EndUpdate();
    }

    private void ApplyFilter()
    {
        _previewGeneration++;
        string? path = (_databaseList.SelectedItem as DatabaseFilter)?.Path;
        _visibleEntries = path is null ? _allEntries : _allEntries.Where(x => x.DatabasePath == path).ToList();
        _generation++;
        _thumbnailIndexes.Clear();
        _pendingThumbnails.Clear();
        _failedThumbnails.Clear();
        while (_thumbnailQueue.TryDequeue(out _)) { }
        _images.Images.Clear();
        _images.Images.Add(CreatePlaceholder());
        _entryList.VirtualListSize = _visibleEntries.Count;
        _entryList.Invalidate();
        SetPreview(null);
        if (!_busy) _status.Text = $"表示中: {_visibleEntries.Count:N0} 件 / 全 {_allEntries.Count:N0} 件";
    }

    private void QueueThumbnail(int index, ThumbcacheEntry entry)
    {
        if (_failedThumbnails.Contains(index) || !_pendingThumbnails.Add(index)) return;
        _thumbnailQueue.Enqueue((index, entry, _generation));
        StartThumbnailWorker();
    }

    private void StartThumbnailWorker()
    {
        if (Interlocked.CompareExchange(ref _thumbnailWorkerRunning, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                while (_thumbnailQueue.TryDequeue(out var request))
                {
                    Bitmap? thumbnail = null;
                    try
                    {
                        using var image = DecodeImage(request.Entry);
                        thumbnail = MakeThumbnail(image);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException or InvalidDataException)
                    {
                        // 壊れた画像はプレースホルダーのまま表示する。
                    }
                    if (IsDisposed || !IsHandleCreated) { thumbnail?.Dispose(); continue; }
                    Bitmap? ready = thumbnail;
                    try
                    {
                        BeginInvoke(() =>
                        {
                            if (IsDisposed || request.Generation != _generation)
                            {
                                ready?.Dispose();
                                return;
                            }
                            _pendingThumbnails.Remove(request.Index);
                            if (ready is not null)
                            {
                                if (_images.Images.Count >= 2048)
                                {
                                    _images.Images.Clear();
                                    _images.Images.Add(CreatePlaceholder());
                                    _thumbnailIndexes.Clear();
                                    _entryList.Invalidate();
                                }
                                _images.Images.Add(ready);
                                ready.Dispose();
                                _thumbnailIndexes[request.Index] = _images.Images.Count - 1;
                                if (request.Index < _entryList.VirtualListSize)
                                    _entryList.RedrawItems(request.Index, request.Index, false);
                            }
                            else _failedThumbnails.Add(request.Index);
                        });
                    }
                    catch (InvalidOperationException) { ready?.Dispose(); }
                    await Task.Yield();
                }
            }
            finally
            {
                Interlocked.Exchange(ref _thumbnailWorkerRunning, 0);
                if (!_thumbnailQueue.IsEmpty && !IsDisposed) StartThumbnailWorker();
            }
        });
    }

    private async Task UpdatePreviewAsync()
    {
        int generation = ++_previewGeneration;
        if (_entryList.SelectedIndices.Count == 0)
        {
            SetPreview(null);
            return;
        }
        int index = _entryList.SelectedIndices[0];
        if (index >= _visibleEntries.Count) return;
        var entry = _visibleEntries[index];
        _previewInfo.Text = $"{entry.DatabaseName}{Environment.NewLine}{entry.Hash:X16}{Environment.NewLine}読み込み中...";
        Bitmap? bitmap = null;
        try { bitmap = await Task.Run(() => DecodeImage(entry)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException or InvalidDataException)
        {
            if (generation == _previewGeneration)
                _previewInfo.Text = $"画像を表示できません。{Environment.NewLine}{ex.Message}" +
                    (ex is UnauthorizedAccessException ? $"{Environment.NewLine}管理者として実行してください。" : "");
        }
        if (generation != _previewGeneration || IsDisposed) { bitmap?.Dispose(); return; }
        if (bitmap is null) return;
        SetPreview(bitmap);
        _previewInfo.Text = $"{entry.DatabaseName}{Environment.NewLine}ハッシュ: {entry.Hash:X16}{Environment.NewLine}" +
            $"{entry.FormatName} / {bitmap.Width}×{bitmap.Height} / {entry.DataSize:N0} バイト";
    }

    private void SetPreview(Bitmap? bitmap)
    {
        var old = _preview.Image;
        _preview.Image = bitmap;
        old?.Dispose();
        if (bitmap is null) _previewInfo.Text = "画像を選択してください";
    }

    private async Task SaveAsync(bool all)
    {
        if (_busy) return;
        List<ThumbcacheEntry> targets = all ? [.. _visibleEntries]
            : _entryList.SelectedIndices.Cast<int>().Where(i => i < _visibleEntries.Count)
                .Select(i => _visibleEntries[i]).ToList();
        if (targets.Count == 0)
        {
            MessageBox.Show(this, all ? "保存する画像がありません。" : "画像を選択してください。",
                "保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dialog = new FolderBrowserDialog { Description = "画像の保存先を選択" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string destination = dialog.SelectedPath;
        SetBusy(true);
        _progress.Visible = true;
        _progress.Maximum = targets.Count;
        _progress.Value = 0;
        int saved = 0;
        var errors = new List<string>();
        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                var entry = targets[i];
                _status.Text = $"保存中: {i + 1:N0}/{targets.Count:N0}";
                try
                {
                    await Task.Run(() => SaveEntry(entry, destination));
                    saved++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    errors.Add($"{entry.DatabaseName} / {entry.Hash:X16}: {ex.Message}");
                }
                _progress.Value = i + 1;
            }
            _status.Text = $"保存完了: {saved:N0} 件" + (errors.Count > 0 ? $" / 失敗 {errors.Count:N0} 件" : "");
            if (errors.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, errors.Take(20)), "保存結果",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _progress.Visible = false;
            SetBusy(false);
        }
    }

    private static void SaveEntry(ThumbcacheEntry entry, string folder)
    {
        string dbName = Path.GetFileNameWithoutExtension(entry.DatabaseName);
        string baseName = $"{dbName}_{entry.Hash:X16}";
        string output = Path.Combine(folder, $"{baseName}.{entry.Extension}");
        int suffix = 1;
        while (File.Exists(output))
            output = Path.Combine(folder, $"{baseName}_{suffix++}.{entry.Extension}");
        byte[] image = ThumbcacheParser.ReadImage(entry);
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(image);
    }

    private static Bitmap DecodeImage(ThumbcacheEntry entry)
    {
        byte[] bytes = ThumbcacheParser.ReadImage(entry);
        using var stream = new MemoryStream(bytes, false);
        using var image = Image.FromStream(stream, false, true);
        return new Bitmap(image);
    }

    private static Bitmap MakeThumbnail(Image image)
    {
        var bitmap = new Bitmap(96, 96);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.WhiteSmoke);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        double scale = Math.Min(96.0 / image.Width, 96.0 / image.Height);
        int width = Math.Max(1, (int)Math.Round(image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(image.Height * scale));
        graphics.DrawImage(image, (96 - width) / 2, (96 - height) / 2, width, height);
        return bitmap;
    }

    private static Bitmap CreatePlaceholder()
    {
        var bitmap = new Bitmap(96, 96);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Gainsboro);
        using var pen = new Pen(Color.DarkGray, 2);
        graphics.DrawRectangle(pen, 16, 20, 64, 56);
        graphics.DrawLine(pen, 21, 70, 42, 48);
        graphics.DrawLine(pen, 42, 48, 55, 60);
        graphics.DrawLine(pen, 55, 60, 73, 38);
        return bitmap;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _loadButton.Enabled = !busy;
        _saveSelectedButton.Enabled = !busy;
        _saveAllButton.Enabled = !busy;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _previewGeneration++;
            _preview.Image?.Dispose();
            _images.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record DatabaseFilter(string? Path, string Label)
    {
        public override string ToString() => Label;
    }
}
