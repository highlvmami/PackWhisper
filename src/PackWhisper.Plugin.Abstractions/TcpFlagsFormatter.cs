namespace PackWhisper.Plugin.Abstractions;

public static class TcpFlagsFormatter
{
    // Wireshark order, most familiar first.
    private static readonly (TcpFlags Flag, string Name)[] Order =
    [
        (TcpFlags.Syn, "SYN"), (TcpFlags.Fin, "FIN"), (TcpFlags.Rst, "RST"), (TcpFlags.Psh, "PSH"),
        (TcpFlags.Ack, "ACK"), (TcpFlags.Urg, "URG"), (TcpFlags.Ece, "ECE"), (TcpFlags.Cwr, "CWR"),
        (TcpFlags.Ns, "NS"),
    ];

    /// <summary>Flag names that are set, e.g. <c>["SYN", "ACK"]</c>.</summary>
    public static IReadOnlyList<string> Names(TcpFlags flags) =>
        Order.Where(o => flags.HasFlag(o.Flag)).Select(o => o.Name).ToArray();

    /// <summary>E.g. <c>SYN, ACK</c>; <c>&lt;none&gt;</c> when no flag is set.</summary>
    public static string Format(TcpFlags flags)
    {
        var names = Names(flags);
        return names.Count == 0 ? "<none>" : string.Join(", ", names);
    }
}
