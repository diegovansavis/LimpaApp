using System.Windows;
using System.Windows.Threading;

namespace LimpaApp;

public partial class App : System.Windows.Application
{
    public App()
    {
        DispatcherUnhandledException += OnUnhandled;
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try { Services.Logger.Log("ERRO NAO TRATADO: " + e.Exception); } catch { }
        MessageBox.Show(Services.Loc.T("Ocorreu um erro inesperado:") + "\n\n" + e.Exception.Message, "LimpaApp", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
