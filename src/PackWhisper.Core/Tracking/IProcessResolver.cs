using System.Net;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Tracking;

/// <summary>
/// Finds the process (application) that owns a local socket (A5). Live capture uses the
/// Windows socket tables; capture files have no process information.
/// </summary>
public interface IProcessResolver
{
    /// <summary>Owner of the local endpoint, or null when not (yet) known.</summary>
    /// <param name="transport"><see cref="ProtocolIds.Tcp"/> or <see cref="ProtocolIds.Udp"/>.</param>
    ProcessRef? Resolve(string transport, IPEndPoint local);
}
