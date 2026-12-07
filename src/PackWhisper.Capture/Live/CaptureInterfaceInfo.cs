namespace PackWhisper.Capture.Live;

public enum InterfaceKind { Ethernet, WiFi, Loopback, Virtual, Other }

/// <summary>A network interface as shown in the interface picker (A1).</summary>
/// <param name="Id">Capture device name, e.g. <c>\Device\NPF_{GUID}</c>. Stable across restarts.</param>
/// <param name="FriendlyName">Name the user knows, e.g. "Wi-Fi".</param>
/// <param name="Description">Adapter model, e.g. "Intel(R) Wi-Fi 6 AX201".</param>
/// <param name="Addresses">IPv4 and IPv6 addresses.</param>
/// <param name="HasGateway">Has a default gateway, i.e. likely carries internet traffic.</param>
/// <param name="IsDefault">Pre-selected choice: the active internet connection.</param>
/// <param name="BytesReceived">Counter used by the UI's activity indicator; null if unknown.</param>
public sealed record CaptureInterfaceInfo(
    string Id,
    string FriendlyName,
    string Description,
    InterfaceKind Kind,
    IReadOnlyList<string> Addresses,
    string? MacAddress,
    bool IsUp,
    bool HasGateway,
    bool IsDefault,
    long? BytesReceived,
    long? BytesSent);
