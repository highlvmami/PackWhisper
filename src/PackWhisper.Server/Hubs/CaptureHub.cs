using Microsoft.AspNetCore.SignalR;

namespace PackWhisper.Server.Hubs;

/// <summary>
/// Live event stream to the UI (SignalR). Server → client messages:
/// <c>packets</c> (PacketRowDto[] batch) and <c>status</c> (SessionStatusDto).
/// Clients only listen; commands go through the REST API.
/// </summary>
public sealed class CaptureHub : Hub
{
    public const string Path = "/hubs/capture";
}
