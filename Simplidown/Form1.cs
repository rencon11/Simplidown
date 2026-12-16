using System.Runtime.InteropServices;
using System.Text;
using Simplidown.Editor;

namespace Simplidown;

public partial class Form1 : Form
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly MarkdownEditorControl _editor;
    private readonly Panel _toolbar;
    private readonly Panel _toolbarBorder;
    private readonly Panel _statusBar;
    private readonly Panel _statusBorder;

    private readonly Button _btnNew;
    private readonly Button _btnOpen;
    private readonly Button _btnSave;
    private readonly Button _btnMode;
    private readonly Button _btnTheme;

    private readonly Label _lblFileStatus;
    private readonly Label _lblStats;
    private readonly ToolTip _toolTip = new();

    private bool _isDarkTheme = true;

    private const string WelcomeMarkdown = """
        # Simplidown へようこそ

        シンプルで軽量な **リアルタイム Live Preview** 対応 Markdown エディタです。
        カーソルがある箇所だけ構文記号が表示され、離れると即座にプレビュー表示になります。

        ## リストとタスク
        - `- ` と入力するとリアルタイムに箇条書きへ変換されます
          - `Tab` / `Shift+Tab` でネスト階層を調整できます
          - `Enter` で次の項目を自動継続、空行で `Enter` すると終了します
        - [ ] チェックボックスはクリックで直接切り替えられます
        - [x] 完了したタスクには自動で取り消し線が入ります

        ## インライン装飾と引用
        **太字 (`Ctrl+B`)**、*斜体 (`Ctrl+I`)*、~~取り消し線 (`Ctrl+Shift+X`)~~、`インラインコード (Ctrl+E)`、==ハイライト (`Ctrl+Shift+H`)==、[リンク (Ctrl+クリック)](https://github.com) に対応しています。

        ## LaTeX 数式
        同一行に $\frac{a}{b}$ や $x^2 + y^2 = r^2$、$\sqrt{a^2 + b^2}$、$\sum_{i=1}^{n} i = \frac{n(n+1)}{2}$ のようなインライン数式（`Ctrl+Shift+M`）を埋め込めます。

        $$
        x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}
        $$

        ## テーブル
        | 要素A | 要素B | 要素C |
        | --- | :---: | ---: |
        | 値A | **中央揃え** | `右揃え` |
        | セルクリックで編集 | *斜体* や $x^2$ も対応 | 100 |

        > 引用ブロックはこのように左ライン付きで表示されます。
        > `Ctrl+M` でソース表示、`Ctrl+T` でライト/ダークテーマを切り替えられます。

        > [!CAUTION]
        > これは警告ブロックです。`[!NOTE]`、`[!TIP]`、`[!IMPORTANT]`、`[!WARNING]`、`[!DANGER]` なども色分け表示されます。

        ---

        ```csharp
        // コードブロックも等幅フォントで綺麗に描画されます
        Console.WriteLine("Hello, Simplidown!");
        ```
        """;

    public Form1(string? initialFilePath = null)
    {
        InitializeComponent();

        Text = "Simplidown";
        ShowIcon = true;
        LoadAppIcon();
        MinimumSize = new Size(560, 380);
        Size = new Size(1020, 720);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        KeyPreview = false;

        // Top minimal toolbar
        _toolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(10, 5, 10, 5)
        };

        _toolbarBorder = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1
        };

        var leftButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = Padding.Empty,
            Margin = Padding.Empty
        };

        var rightButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = Padding.Empty,
            Margin = Padding.Empty
        };

        _btnNew = CreateToolbarButton("新規", "新規ドキュメント (Ctrl+N)");
        _btnOpen = CreateToolbarButton("開く", "ファイルを開く (Ctrl+O)");
        _btnSave = CreateToolbarButton("保存", "保存 (Ctrl+S)");
        _btnMode = CreateToolbarButton("Live Preview", "表示モード切替 (Ctrl+M)");
        _btnTheme = CreateToolbarButton("Dark", "テーマ切替 (Ctrl+T)");

        _btnNew.Click += (_, _) => NewFile();
        _btnOpen.Click += (_, _) => OpenFileDialog();
        _btnSave.Click += (_, _) => SaveFile(saveAs: false);
        _btnMode.Click += (_, _) => ToggleMode();
        _btnTheme.Click += (_, _) => ToggleTheme();

        leftButtons.Controls.AddRange([_btnNew, _btnOpen, _btnSave]);
        rightButtons.Controls.AddRange([_btnMode, _btnTheme]);
        _toolbar.Controls.Add(leftButtons);
        _toolbar.Controls.Add(rightButtons);

        // Bottom minimal status bar
        _statusBorder = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 1
        };

        _statusBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 26,
            Padding = new Padding(12, 0, 12, 0)
        };

        _lblFileStatus = new Label
        {
            Dock = DockStyle.Left,
            AutoSize = false,
            Width = 360,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Yu Gothic UI", 8.5f)
        };

        _lblStats = new Label
        {
            Dock = DockStyle.Right,
            AutoSize = false,
            Width = 360,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Yu Gothic UI", 8.5f)
        };

        _statusBar.Controls.Add(_lblFileStatus);
        _statusBar.Controls.Add(_lblStats);

        // Main Live Preview editor
        _editor = new MarkdownEditorControl
        {
            Dock = DockStyle.Fill
        };

        _editor.Document.DocumentChanged += (_, _) => UpdateWindowAndStatus();
        _editor.Document.SelectionChanged += (_, _) => UpdateStatusStats();
        _editor.ModeChanged += (_, _) => UpdateModeButton();

        // Add in WinForms docking order (Fill first, then borders, then outer bars)
        Controls.Add(_editor);
        Controls.Add(_toolbarBorder);
        Controls.Add(_toolbar);
        Controls.Add(_statusBorder);
        Controls.Add(_statusBar);

        ApplyTheme(EditorTheme.Dark);

        if (!string.IsNullOrWhiteSpace(initialFilePath) && File.Exists(initialFilePath))
        {
            LoadFile(initialFilePath);
        }
        else
        {
            _editor.Document.LoadText(WelcomeMarkdown);
        }

        UpdateWindowAndStatus();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBarTheme(_isDarkTheme);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _editor.Focus();
    }

    private void LoadAppIcon()
    {
        try
        {
            using var stream = typeof(Form1).Assembly.GetManifestResourceStream("Simplidown.icon.ico");
            if (stream != null)
            {
                Icon = new Icon(stream);
                return;
            }
            var associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (associated != null)
            {
                Icon = associated;
            }
        }
        catch
        {
            // Keep default icon if loading fails
        }
    }

    private Button CreateToolbarButton(string text, string tooltip)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(54, 28),
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            TabStop = false,
            Font = new Font("Yu Gothic UI", 9f),
            Padding = new Padding(8, 0, 8, 0),
            Margin = new Padding(0, 1, 6, 0)
        };
        btn.FlatAppearance.BorderSize = 1;
        _toolTip.SetToolTip(btn, tooltip);
        return btn;
    }

    private void ApplyTheme(EditorTheme theme)
    {
        _editor.Theme = theme;
        BackColor = theme.WindowBackground;

        _toolbar.BackColor = theme.ToolbarBackground;
        _toolbarBorder.BackColor = theme.ToolbarBorder;
        _statusBar.BackColor = theme.ToolbarBackground;
        _statusBorder.BackColor = theme.ToolbarBorder;

        _lblFileStatus.ForeColor = theme.TextMuted;
        _lblStats.ForeColor = theme.TextMuted;

        foreach (Button btn in new[] { _btnNew, _btnOpen, _btnSave, _btnMode, _btnTheme })
        {
            btn.BackColor = theme.ToolbarBackground;
            btn.ForeColor = theme.TextPrimary;
            btn.FlatAppearance.BorderColor = theme.ToolbarBorder;
            btn.FlatAppearance.MouseOverBackColor = theme.ActiveLineBackground;
            btn.FlatAppearance.MouseDownBackColor = theme.AccentSoft;
        }

        _btnTheme.Text = _isDarkTheme ? "Dark" : "Light";
        ApplyTitleBarTheme(_isDarkTheme);
    }

    private void ApplyTitleBarTheme(bool dark)
    {
        if (!IsHandleCreated) return;
        int value = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
    }

    private void ToggleTheme()
    {
        _isDarkTheme = !_isDarkTheme;
        ApplyTheme(_isDarkTheme ? EditorTheme.Dark : EditorTheme.Light);
        _editor.Focus();
    }

    private void ToggleMode()
    {
        _editor.SourceMode = !_editor.SourceMode;
        _editor.Focus();
    }

    private void UpdateModeButton()
    {
        _btnMode.Text = _editor.SourceMode ? "Source" : "Live Preview";
        UpdateStatusStats();
    }

    private void UpdateWindowAndStatus()
    {
        string fileName = string.IsNullOrEmpty(_editor.Document.FilePath)
            ? "無題.md"
            : Path.GetFileName(_editor.Document.FilePath);

        string dirtyMark = _editor.Document.IsDirty ? "● " : "";
        Text = $"{dirtyMark}{fileName} - Simplidown";

        _lblFileStatus.Text = string.IsNullOrEmpty(_editor.Document.FilePath)
            ? (_editor.Document.IsDirty ? "無題 (未保存)" : "無題")
            : (_editor.Document.IsDirty ? $"{_editor.Document.FilePath} *" : _editor.Document.FilePath);

        UpdateStatusStats();
    }

    private void UpdateStatusStats()
    {
        var (chars, words, lines) = _editor.Document.GetStats();
        int line = _editor.Document.Caret.Line + 1;
        int col = _editor.Document.Caret.Column + 1;
        string mode = _editor.SourceMode ? "Source" : "Live";
        _lblStats.Text = $"Ln {line}, Col {col}   |   {chars} 文字   {words} 語   {lines} 行   |   {mode}";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.N:
                NewFile();
                return true;
            case Keys.Control | Keys.O:
                OpenFileDialog();
                return true;
            case Keys.Control | Keys.S:
                SaveFile(saveAs: false);
                return true;
            case Keys.Control | Keys.Shift | Keys.S:
                SaveFile(saveAs: true);
                return true;
            case Keys.Control | Keys.M:
                ToggleMode();
                return true;
            case Keys.Control | Keys.T:
                ToggleTheme();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool ConfirmDiscardIfDirty()
    {
        if (!_editor.Document.IsDirty) return true;

        var result = MessageBox.Show(
            this,
            "未保存の変更があります。保存しますか？",
            "Simplidown",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);

        if (result == DialogResult.Cancel) return false;
        if (result == DialogResult.Yes) return SaveFile(saveAs: false);
        return true;
    }

    private void NewFile()
    {
        if (!ConfirmDiscardIfDirty()) return;
        _editor.Document.LoadText(string.Empty, null);
        _editor.Focus();
    }

    private void OpenFileDialog()
    {
        if (!ConfirmDiscardIfDirty()) return;

        using var dialog = new OpenFileDialog
        {
            Title = "Markdown ファイルを開く",
            Filter = "Markdown (*.md;*.markdown)|*.md;*.markdown|テキストファイル (*.txt)|*.txt|すべてのファイル (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            LoadFile(dialog.FileName);
        }
        _editor.Focus();
    }

    private void LoadFile(string path)
    {
        try
        {
            string content = File.ReadAllText(path, Encoding.UTF8);
            _editor.Document.LoadText(content, path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"ファイルを開けませんでした:\n{ex.Message}", "Simplidown", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool SaveFile(bool saveAs)
    {
        string? targetPath = _editor.Document.FilePath;

        if (saveAs || string.IsNullOrEmpty(targetPath))
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Markdown ファイルを保存",
                Filter = "Markdown (*.md)|*.md|テキストファイル (*.txt)|*.txt|すべてのファイル (*.*)|*.*",
                DefaultExt = "md",
                FileName = string.IsNullOrEmpty(targetPath) ? "note.md" : Path.GetFileName(targetPath)
            };

            if (dialog.ShowDialog(this) != DialogResult.OK)
                return false;

            targetPath = dialog.FileName;
        }

        try
        {
            File.WriteAllText(targetPath, _editor.Document.GetAllText(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _editor.Document.MarkSaved(targetPath);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"ファイルを保存できませんでした:\n{ex.Message}", "Simplidown", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    protected override void OnDragEnter(DragEventArgs drgevent)
    {
        base.OnDragEnter(drgevent);
        if (drgevent.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            drgevent.Effect = DragDropEffects.Copy;
        }
    }

    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        base.OnDragDrop(drgevent);
        if (drgevent.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            if (File.Exists(files[0]) && ConfirmDiscardIfDirty())
            {
                LoadFile(files[0]);
            }
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!ConfirmDiscardIfDirty())
        {
            e.Cancel = true;
        }
    }
}
