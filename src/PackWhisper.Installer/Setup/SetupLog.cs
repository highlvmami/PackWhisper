namespace PackWhisper.Installer.Setup;

/// <summary>Setup log in %TEMP%; its path is shown on the finish page when something fails.</summary>
public sealed class SetupLog
{
    private readonly object _gate = new();

    public SetupLog()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"PackWhisper-setup-{DateTime.Now:yyyyMMdd-HHmmss}.log");
    }

    public string Path { get; }

    public event Action<string>? Line;

    public void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
        lock (_gate)
        {
            try
            {
                File.AppendAllText(Path, line + Environment.NewLine);
            }
            catch (IOException)
            {
                // logging must never break setup
            }
        }

        Line?.Invoke(line);
    }
}
