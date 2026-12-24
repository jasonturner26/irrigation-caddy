using System.Reflection;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class ArchitectureTests
{
    private static string[] AppReferences(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("IrrigationCaddy")).Order()];

    [Fact]
    public void Dependencies_point_inwards()
    {
        Assert.Empty(AppReferences(typeof(Domain.Zone).Assembly));
        Assert.Equal(["IrrigationCaddy.Domain"], AppReferences(typeof(Application.Watering.WateringService).Assembly));
        string[] inner = ["IrrigationCaddy.Application", "IrrigationCaddy.Domain"];
        Assert.Equal(inner, AppReferences(typeof(Controllers.IrrigationCaddy.IrrigationCaddyController).Assembly));
        Assert.Equal(inner, AppReferences(typeof(Controllers.Simulator.SimulatedController).Assembly));
        Assert.Equal(inner, AppReferences(typeof(Infrastructure.AppDbContext).Assembly));
    }
}
