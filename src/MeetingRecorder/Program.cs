using NAudio.MediaFoundation;

namespace MeetingRecorder;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Updater.CleanupOldVersion();
        MediaFoundationApi.Startup();
        try
        {
            Application.Run(new MainForm());
        }
        finally
        {
            MediaFoundationApi.Shutdown();
        }
    }
}
