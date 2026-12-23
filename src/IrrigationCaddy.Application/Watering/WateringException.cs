namespace IrrigationCaddy.Application.Watering;

/// <summary>A request that can't be carried out, with a message for the user.</summary>
public sealed class WateringException(string message) : Exception(message);
