using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;

namespace RouterTray;

// One XAML application per UI thread, shared from first-run setup through the lifetime of the tray.
internal sealed class TrayXamlRuntime : IDisposable, IMessageFilter
{
    private DispatcherQueueController? _controller;
    private IslandApplication? _app;

    public void Initialize()
    {
        if (_app != null)
        {
            return;
        }

        if (DispatcherQueue.GetForCurrentThread() == null)
        {
            _controller = DispatcherQueueController.CreateOnCurrentThread();
        }
        _app = new IslandApplication();
        Application.AddMessageFilter(this);
    }

    public void Dispose()
    {
        Application.RemoveMessageFilter(this);
        _app?.Manager.Dispose();
        _controller?.ShutdownQueue();
        _app = null;
        _controller = null;
    }

    private sealed class IslandApplication : Microsoft.UI.Xaml.Application, IXamlMetadataProvider
    {
        private readonly XamlControlsXamlMetaDataProvider _controls = new();
        public WindowsXamlManager Manager { get; }

        public IslandApplication() => Manager = WindowsXamlManager.InitializeForCurrentThread();

        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args) =>
            Resources.MergedDictionaries.Add(new XamlControlsResources());

        IXamlType IXamlMetadataProvider.GetXamlType(string name) => _controls.GetXamlType(name);
        IXamlType IXamlMetadataProvider.GetXamlType(Type type) => _controls.GetXamlType(type);
        XmlnsDefinition[] IXamlMetadataProvider.GetXmlnsDefinitions() => _controls.GetXmlnsDefinitions();
    }

    // The WinForms message loop must offer keyboard and pointer input to the island first.
    public bool PreFilterMessage(ref Message m)
    {
        var msg = new NativeMessage { Hwnd = m.HWnd, Message = (uint)m.Msg, WParam = m.WParam, LParam = m.LParam };
        return ContentPreTranslateMessage(ref msg);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam, LParam;
        public int Time, X, Y;
    }

    [DllImport("Microsoft.UI.Windowing.Core.dll")]
    private static extern bool ContentPreTranslateMessage(ref NativeMessage message);
}
