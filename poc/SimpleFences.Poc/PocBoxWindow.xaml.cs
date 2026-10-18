using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using SimpleFences.Shell;

namespace SimpleFences.Poc;

public sealed record PocItem(string Name, ImageSource Image);

public sealed record DropRecord(string[] Paths, DragDropEffects OfferedEffects);

public partial class PocBoxWindow : Window
{
    private readonly DropTargetHelper _dropHelper = new();
    private TaskCompletionSource<DropRecord?>? _dropWaiter;

    public PocBoxWindow()
    {
        InitializeComponent();
        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        DragLeave += (_, _) => _dropHelper.DragLeave();
        Drop += OnDrop;
        Closed += (_, _) => _dropHelper.Dispose();
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    public void SetItems(IEnumerable<PocItem> items) => Items.ItemsSource = items.ToList();

    public Task<DropRecord?> WaitForDropAsync(TimeSpan timeout)
    {
        _dropWaiter = new TaskCompletionSource<DropRecord?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiter = _dropWaiter;
        _ = Task.Delay(timeout).ContinueWith(_ => waiter.TrySetResult(null), TaskScheduler.Default);
        return waiter.Task;
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Move : DragDropEffects.None;
        _dropHelper.DragEnter(Handle, e.Data, DesktopLayer.GetCursorPosition(), (DropEffects)e.Effects);
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Move : DragDropEffects.None;
        _dropHelper.DragOver(DesktopLayer.GetCursorPosition(), (DropEffects)e.Effects);
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var paths = e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
        _dropHelper.Drop(e.Data, DesktopLayer.GetCursorPosition(), DropEffects.Move);
        DropStatus.Text = $"Đã nhận {paths.Length} mục qua OLE drop";
        var offered = e.AllowedEffects;

        // PoC does not move anything; report "none" (optimized-move protocol) so the source deletes nothing.
        e.Effects = DragDropEffects.None;
        e.Handled = true;
        _dropWaiter?.TrySetResult(new DropRecord(paths, offered));
    }
}
