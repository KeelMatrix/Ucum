using Xunit;

namespace KeelMatrix.Ucum.Tests;

public sealed class ConversionTests
{
    [Fact]
    public void DocumentedBatchUsesTheSamePlanForBothTemperatures()
    {
        using var session = UcumSession.Create();
        var plan = session.Compile("Cel", "K").Value;
        Assert.Equal(new[] { 310.15, 273.15 }, plan.ConvertBatch(new[] { 37d, 0d }).Value);
        Assert.Same(plan, session.Compile("Cel", "K").Value);
    }
}
