namespace IrrigationCaddy.Application.Controllers;

public interface IControllerFactory
{
    /// <summary>True when this only pretends to water.</summary>
    bool IsSimulator { get; }
    IIrrigationController Connect(string address);
}
