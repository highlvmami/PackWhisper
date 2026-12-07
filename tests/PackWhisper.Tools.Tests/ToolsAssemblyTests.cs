namespace PackWhisper.Tools.Tests;

// The J-group tools and their tests arrive in stage 10.
public class ToolsAssemblyTests
{
    [Fact]
    public void Assembly_loads() => Assert.Equal("PackWhisper.Tools", ToolsAssembly.Assembly.GetName().Name);
}
