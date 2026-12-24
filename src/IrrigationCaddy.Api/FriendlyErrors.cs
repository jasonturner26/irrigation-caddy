using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Application.Weather;
using Microsoft.AspNetCore.Diagnostics;

namespace IrrigationCaddy.Api;

/// <summary>Turns expected failures into messages that the web app can show as they are.</summary>
internal sealed class FriendlyErrors : IExceptionHandler
{
    /// <summary>Null for failures whose message isn't meant for people.</summary>
    public static int? StatusFor(Exception exception) => exception switch
    {
        InvalidInputException => StatusCodes.Status400BadRequest,
        WateringException => StatusCodes.Status409Conflict,
        ControllerException or WeatherException => StatusCodes.Status502BadGateway,
        _ => null,
    };

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (StatusFor(exception) is not { } status) return false;
        await Results.Problem(exception.Message, statusCode: status).ExecuteAsync(context);
        return true;
    }
}
