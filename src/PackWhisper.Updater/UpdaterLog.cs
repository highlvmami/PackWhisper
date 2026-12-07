namespace PackWhisper.Updater;

/// <summary>Plain text log (logs/updater-YYYYMMDD.log). Never contains user data.</summary>
internal sealed class UpdaterLog(string directory)
{
    public void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, $"updater-{DateTime.Now:yyyyMMdd}.log"),
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
