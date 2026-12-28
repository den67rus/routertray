using System.ComponentModel;
using System.Diagnostics;

namespace RouterTray;

internal sealed class TokenHttpsActions : FlowLayoutPanel
{
    private readonly Button _configure;
    private Uri? _setupPage;

    public TokenHttpsActions(Action retry)
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Top;
        Margin = Padding.Empty;
        Visible = false;

        _configure = new Button
        {
            Text = UiText.TokenHttpsConfigure,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            UseVisualStyleBackColor = true,
            Margin = new Padding(0, 4, 12, 0),
            Padding = new Padding(4, 2, 4, 2)
        };
        _configure.Click += (_, _) => OpenSettings(this, _setupPage);
        var repeat = new LinkLabel
        {
            Text = UiText.TokenHttpsRetry,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 0, 0)
        };
        repeat.LinkClicked += (_, _) => retry();
        Controls.Add(_configure);
        Controls.Add(repeat);
    }

    public void ShowFailure(Label hint, RouterHttpsResult result)
    {
        _setupPage = result.SetupPage;
        _configure.Visible = _setupPage is not null;
        hint.Text = _setupPage is null
            ? UiText.TokenHttpsCheckFailedMessage
            : UiText.TokenHttpsNotFound(result.DnsServiceName);
        Visible = true;
    }

    public void ShowRetry()
    {
        _setupPage = null;
        _configure.Visible = false;
        Visible = true;
    }

    internal static void OpenSettings(IWin32Window owner, Uri? setupPage)
    {
        if (setupPage is null)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(setupPage.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            MessageBox.Show(owner, UiText.SetupConnectionUnreachable, UiText.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
