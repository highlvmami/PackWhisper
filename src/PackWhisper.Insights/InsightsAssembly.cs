namespace PackWhisper.Insights;

/// <summary>Marker for plugin discovery. Analyzers (F/N groups) arrive in stage 7.</summary>
public static class InsightsAssembly
{
    public static System.Reflection.Assembly Assembly => typeof(InsightsAssembly).Assembly;
}
