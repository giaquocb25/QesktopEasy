using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SimpleFences.Shell;

namespace SimpleFences.Poc;

/// <summary>Small topmost window that starts a real shell drag (SHDoDragDrop) of one file on mouse down.</summary>
internal sealed class PocDragSource : Window
{
    private readonly string _path;

    public PocDragSource(string path)
    {
        _path = path;
        Width = 120;
        Height = 90;
        WindowStyle = WindowStyle.ToolWindow;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Title = "drag source";
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x57, 0x9A));
        Content = new TextBlock { Text = "Kéo từ đây", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        PreviewMouseLeftButtonDown += OnMouseDown;
    }

    public DropEffects Result { get; private set; }

    public bool DragStarted { get; private set; }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        DragStarted = true;
        e.Handled = true;
        Result = ShellDragDrop.DoDragDrop(new WindowInteropHelper(this).Handle, [_path], DropEffects.Move | DropEffects.Copy | DropEffects.Link);
    }
}
