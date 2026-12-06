using System.Windows;
using System.Windows.Interop;
using MouseStabilizer.App.ViewModels;

namespace MouseStabilizer.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private HwndSourceHook? _messageHook;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (source is null)
            throw new InvalidOperationException("Unable to initialize the native window source.");

        _messageHook = WndProc;
        source.AddHook(_messageHook);
        _viewModel.AttachToWindow(source.Handle);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        _viewModel.ProcessWindowMessage(msg, wParam);
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_messageHook is not null)
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.RemoveHook(_messageHook);
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}