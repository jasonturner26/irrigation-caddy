namespace IrrigationCaddy.Application.Controllers;

/// <summary>Makes controllers of one kind. Register one per adapter.</summary>
public interface IControllerConnector
{
    /// <summary>Stored in settings, so it must never change.</summary>
    string Type { get; }
    string DisplayName { get; }
    bool NeedsAddress { get; }
    IIrrigationController Connect(string? address);
}
