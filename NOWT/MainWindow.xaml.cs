using System.Windows;
using CommunityToolkit.Mvvm.DependencyInjection;
using NOWT.ViewModels;

namespace NOWT;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = Ioc.Default.GetRequiredService<MainViewModel>();
        ((App)Application.Current).WindowPlace.Register(this);
    }

    // Closing hides NOWT to the tray when that's turned on in its settings.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (Helpers.Tray.CloseToTray(this))
            e.Cancel = true;
        base.OnClosing(e);
    }
}
