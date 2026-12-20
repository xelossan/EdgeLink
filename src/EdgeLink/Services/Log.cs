using System.IO;

namespace EdgeLink.Services;

internal static class Log {
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(AppController.DataDirectory, "edgelink.log");

    public static void Write(string message, Exception? exception = null)
    {
        try {
            lock (Gate) {
                Directory.CreateDirectory(AppController.DataDirectory);

                // keep it small: start over once it passes a megabyte
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 1_000_000) File.Move(FilePath, FilePath + ".old", overwrite: true);

                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{(exception == null ? "" : Environment.NewLine + exception)}{Environment.NewLine}");
            }
        }
        catch (Exception) {
            // logging must never take the app down
        }
    }
}
