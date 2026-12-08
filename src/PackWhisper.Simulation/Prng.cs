namespace PackWhisper.Simulation;

/// <summary>
/// Small deterministic random source. The same inputs always give the same answer on every machine
/// and .NET version (System.Random makes no such promise), which D6 shareable scenarios rely on.
/// </summary>
public static class Prng
{
    /// <summary>Seeds are limited to 53 bits so that JSON numbers (JavaScript doubles) carry them exactly.</summary>
    public const ulong SafeSeedMask = (1UL << 53) - 1;

    /// <summary>SplitMix64 mixing step.</summary>
    public static ulong Mix(ulong x)
    {
        unchecked
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }

    /// <summary>A number in [0, 1) that depends only on the four inputs.</summary>
    public static double Unit(ulong seed, ulong stream, ulong item, ulong attempt)
    {
        var h = Mix(seed ^ Mix(stream ^ Mix(item ^ Mix(attempt))));
        return (h >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>
    /// "Is this transmission lost?" Decided by (seed, stream, segment, attempt) and not by the order in which
    /// packets happen to be sent, so two algorithms run with the same seed face exactly the same bad luck
    /// (D2, D3: "same loss pattern").
    /// </summary>
    public static bool Lost(ulong seed, ulong stream, ulong item, ulong attempt, double probability) =>
        probability > 0 && Unit(seed, stream, item, attempt) < probability;
}
