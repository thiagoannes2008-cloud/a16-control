using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;

namespace A16Control.App;

public partial class MainWindow : FluentWindow
{
    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = App.VM;
        Loaded += (_, _) => Navigate(typeof(Views.HomePage));
    }

    public void Navigate(Type page) => Nav.Navigate(page);

    /// <summary>Cerrar la ventana solo la oculta: la app sigue en la bandeja.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }
}
