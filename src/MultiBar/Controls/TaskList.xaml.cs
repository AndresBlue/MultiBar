using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ManagedShell.Interop;
using MultiBar.Tasks;

namespace MultiBar.Controls;

/// <summary>
/// The app buttons of one bar.
/// </summary>
public partial class TaskList : UserControl
{
    public TaskList()
    {
        InitializeComponent();
    }

    private TaskListViewModel? ViewModel => DataContext as TaskListViewModel;

    private static TaskGroupViewModel? GroupOf(object sender) => (sender as FrameworkElement)?.DataContext as TaskGroupViewModel;

    private void TaskButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement button && GroupOf(sender) is TaskGroupViewModel group)
        {
            group.ButtonRectProvider = () => ScreenRectOf(button);
        }
    }

    private void TaskButton_Unloaded(object sender, RoutedEventArgs e)
    {
        if (GroupOf(sender) is TaskGroupViewModel group)
        {
            group.ButtonRectProvider = null;
        }
    }

    private static NativeMethods.ShortRect? ScreenRectOf(FrameworkElement element)
    {
        if (!element.IsLoaded || PresentationSource.FromVisual(element) == null)
        {
            return null;
        }

        Point topLeft = element.PointToScreen(new Point(0, 0));
        Point bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return new NativeMethods.ShortRect((short)topLeft.X, (short)topLeft.Y, (short)bottomRight.X, (short)bottomRight.Y);
    }

    private void TaskButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        GroupOf(sender)?.RecordPressState();
    }

    private void TaskButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null)
        {
            GroupOf(sender)?.Activate(ViewModel.HMonitor);
        }
    }

    private void TaskButton_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        // Middle click opens another instance, like on the Windows taskbar
        if (e.ChangedButton == MouseButton.Middle && ViewModel != null)
        {
            GroupOf(sender)?.Launch(ViewModel.HMonitor);
            e.Handled = true;
        }
    }

    private void NewInstanceMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel != null)
        {
            GroupOf(sender)?.Launch(ViewModel.HMonitor);
        }
    }

    private void PinMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (GroupOf(sender) is TaskGroupViewModel group)
        {
            ViewModel?.Pin(group);
        }
    }

    private void UnpinMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (GroupOf(sender) is TaskGroupViewModel group)
        {
            ViewModel?.Unpin(group);
        }
    }

    private void CloseMenuItem_Click(object sender, RoutedEventArgs e)
    {
        GroupOf(sender)?.CloseAll();
    }
}
