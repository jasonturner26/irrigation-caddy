namespace IrrigationCaddy.Application.Controllers;

public enum ControllerProblem
{
    Unreachable,
    /// <summary>Something answered, but it isn't the expected kind of controller.</summary>
    NotRecognised,
    SwitchedOff,
    RainSensorWet,
    /// <summary>The controller accepted a command but didn't carry it out.</summary>
    DidNotObey,
}

public sealed class ControllerException(ControllerProblem problem, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ControllerProblem Problem { get; } = problem;
}
