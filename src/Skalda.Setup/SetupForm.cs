using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Skalda.Setup;

/// <summary>The installer window: where to install, shortcuts, a progress bar. Built in code (no designer files).</summary>
internal sealed class SetupForm : Form
{
    private readonly InstallerEngine _engine;
    private InstallOptions _options;
    private readonly TextBox _folder = new() { Dock = DockStyle.Fill };
    private readonly Button _browse = new() { AutoSize = true };
    private readonly CheckBox _desktop = new() { AutoSize = true };
    private readonly CheckBox _startMenu = new() { AutoSize = true };
    private readonly CheckBox _launch = new() { AutoSize = true };
    private readonly CheckBox _firewall = new() { AutoSize = true };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 1000, Visible = false };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(500, 0) };
    private readonly Button _install = new() { AutoSize = true, MinimumSize = new Size(110, 32) };
    private readonly Button _cancel = new() { AutoSize = true, MinimumSize = new Size(110, 32) };
    private CancellationTokenSource? _cts;
    private bool _finished;

    public SetupForm(InstallerEngine engine, InstallOptions options)
    {
        _engine = engine;
        _options = options;
        _desktop.Checked = options.DesktopShortcut;
        _startMenu.Checked = options.StartMenuShortcut;
        _firewall.Checked = options.AddFirewallException;
        _launch.Enabled = !SetupFirewallHelper.IsProcessElevated();
        _launch.Checked = options.Launch && _launch.Enabled;
        FormClosing += (_, e) =>
        {
            if (_cts is null) return;
            e.Cancel = true;
            _cts.Cancel();
        };
        Text = "Skalda";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? Icon;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        ClientSize = new Size(560, 400);
        Font = new Font("Segoe UI", 9.5f);

        var headerRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        var logoBox = new PictureBox { Size = new Size(36, 36), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 10, 0) };
        using (var iconStream = typeof(SetupForm).Assembly.GetManifestResourceStream("Skalda.Setup.skalda-icon-64.png"))
        {
            if (iconStream is not null)
            {
                using var loaded = Image.FromStream(iconStream);
                logoBox.Image = new Bitmap(loaded);
            }
        }
        var title = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 16f), Margin = new Padding(0, 2, 0, 0) };
        headerRow.Controls.Add(logoBox);
        headerRow.Controls.Add(title);
        var intro = new Label { AutoSize = true, MaximumSize = new Size(510, 0), Margin = new Padding(0, 0, 0, 16) };
        var folderLabel = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        var folderRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, Margin = new Padding(0, 0, 0, 12) };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.Controls.Add(_folder, 0, 0);
        folderRow.Controls.Add(_browse, 1, 0);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, Padding = new Padding(0, 12, 0, 0) };
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_install);

        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(24, 20, 24, 16) };
        layout.Controls.AddRange([headerRow, intro, folderLabel, folderRow, _desktop, _startMenu, _firewall, _launch, new Label { Height = 12 }, _bar, _status]);
        _bar.Width = 510; _bar.Height = 18; _folder.Width = 400; folderRow.Width = 510;
        Controls.Add(layout);
        Controls.Add(buttons);
        buttons.Padding = new Padding(24, 0, 24, 16);

        void Texts()
        {
            title.Text = Strings.T("title");
            intro.Text = Strings.T("intro");
            folderLabel.Text = Strings.T("folder");
            _browse.Text = Strings.T("browse");
            _desktop.Text = Strings.T("desktop");
            _startMenu.Text = Strings.T("startMenu");
            _firewall.Text = SetupFirewallHelper.IsProcessElevated()
                ? Strings.T("firewall")
                : Strings.T("firewallUac");
            _launch.Text = Strings.T("launch");
            _install.Text = Strings.T("install");
            _cancel.Text = Strings.T("cancel");
        }
        Texts();
        _folder.Text = options.InstallDir;
        _browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = _folder.Text, ShowNewFolderButton = true };
            if (dlg.ShowDialog(this) == DialogResult.OK) _folder.Text = Path.Combine(dlg.SelectedPath, Path.GetFileName(dlg.SelectedPath).Equals("Skalda", StringComparison.OrdinalIgnoreCase) ? "" : "Skalda").TrimEnd('\\');
        };
        _install.Click += async (_, _) => await RunAsync();
        _cancel.Click += (_, _) => { Close(); };
        AcceptButton = _install;
        CancelButton = _cancel;
    }

    private async Task RunAsync()
    {
        if (_finished) { Close(); return; }
        _options = _options with { InstallDir = _folder.Text.Trim(), DesktopShortcut = _desktop.Checked, StartMenuShortcut = _startMenu.Checked, AddFirewallException = _firewall.Checked, Launch = _launch.Checked };
        foreach (Control c in new Control[] { _folder, _browse, _desktop, _startMenu, _firewall, _launch, _install }) c.Enabled = false;
        _bar.Visible = true;
        _bar.Value = 0;
        _status.ForeColor = SystemColors.ControlText;
        _cts = new CancellationTokenSource();
        var progress = new Progress<Progress>(p =>
        {
            _bar.Value = Math.Clamp((int)(p.Fraction * 1000), 0, 1000);
            var parts = p.Phase.Split('|');
            _status.Text = parts[0] == "downloading" && parts.Length == 3 && long.TryParse(parts[1], out var got) && long.TryParse(parts[2], out var total)
                ? Strings.T("downloading", total > 0 ? $"{got / 1048576.0:0.0} / {total / 1048576.0:0.0} MB" : $"{got / 1048576.0:0.0} MB")
                : Strings.T(parts[0]);
        });
        try
        {
            await _engine.InstallAsync(_options, progress, _cts.Token);
            _status.Text = _options.AddFirewallException && !_engine.LastFirewallConfigured
                ? Strings.T("doneFirewallSkipped")
                : Strings.T("done");
            _finished = true;
            _install.Text = Strings.T("close");
            _install.Enabled = true;
            _cancel.Visible = false;
        }
        catch (OperationCanceledException)
        {
            BeginInvoke(Close);
        }
        catch (InstallException ex)
        {
            Fail(Strings.Describe(ex));
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
        }
    }

    private void Fail(string message)
    {
        _status.ForeColor = Color.Firebrick;
        _status.Text = Strings.T("failed") + ": " + message;
        foreach (Control c in new Control[] { _folder, _browse, _desktop, _startMenu, _firewall, _launch, _install }) c.Enabled = true;
        _bar.Visible = false;
        _launch.Enabled = !SetupFirewallHelper.IsProcessElevated();
    }
}
