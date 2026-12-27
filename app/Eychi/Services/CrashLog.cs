using System.Text;
namespace Eychi.Services;

/// <summary>When something unexpected breaks, the details go to %LOCALAPPDATA%\Eychi\crash.log so they can be sent for fixing.</summary>
public static class CrashLog
{
    public static string FilePath => Path.Combine(Paths.DataFolder, "crash.log");

    public static void Write(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Paths.DataFolder);
            var f = new FileInfo(FilePath);
            if (f.Exists && f.Length > 500_000) f.Delete();
            File.AppendAllText(FilePath, new StringBuilder().Append("==== ").Append(DateTime.Now.ToString("s")).Append("  v").Append(typeof(CrashLog).Assembly.GetName().Version).Append('\n').Append(Redact.Scrub(e.ToString())).Append("\n\n").ToString());
        }
        catch { }
    }
}
