using System.IO;
using System.Windows;
using SEVideo.Core;

namespace SEVideo;

public partial class App : Application
{
    /// <summary>Einstellungen und Sicherungen; SEVIDEO_DATEN lenkt sie für Tests um.</summary>
    public static string DataDir { get; } = Environment.GetEnvironmentVariable("SEVIDEO_DATEN") is { Length: > 0 } d ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SEVideo");

    MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) =>
        {
            Log(a.Exception); _window?.AutoSave(false);
            MessageBox.Show("Es ist ein Fehler aufgetreten:\n\n" + a.Exception.Message + "\n\nDas Projekt bleibt geöffnet. Bitte sicherheitshalber speichern.", "SEVideo", MessageBoxButton.OK, MessageBoxImage.Error);
            a.Handled = true;
        };
        // Fehler außerhalb der Oberfläche beenden das Programm: vorher noch den letzten Stand sichern
        AppDomain.CurrentDomain.UnhandledException += (_, a) => { if (a.ExceptionObject is Exception x) Log(x); _window?.AutoSave(false); };
        SessionEnding += (_, _) => _window?.SessionEnding();
        var w = _window = new MainWindow();
        MainWindow = w;
        w.Show();
        w.Startup(e.Args);
    }

    public static void Log(Exception ex)
    {
        try { Directory.CreateDirectory(DataDir); File.AppendAllText(Path.Combine(DataDir, "fehler.log"), $"{DateTime.Now:s} {ex}\n\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
