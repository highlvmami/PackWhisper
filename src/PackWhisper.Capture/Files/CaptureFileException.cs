namespace PackWhisper.Capture.Files;

/// <summary>The file is not a pcap/pcapng file or is corrupt. <see cref="Code"/> is an i18n error key.</summary>
public sealed class CaptureFileException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;

    public const string UnknownFormat = "errors.file.unknownFormat";
    public const string Corrupt = "errors.file.corrupt";
}
