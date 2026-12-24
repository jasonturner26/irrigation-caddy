using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Application.Weather;
using Microsoft.AspNetCore.Diagnostics;

namespace IrrigationCaddy.Api;

/// <summary>Turns expected failures into messages that the web app can show as they are.</summary>
internal sealed class FriendlyErrors : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        int? status = exception switch
        {
            InvalidInputException => StatusCodes.Status400BadRequest,
            WateringException => StatusCodes.Status409Conflict,
            ControllerException or WeatherException => StatusCodes.Status502BadGateway,
            _ => null,
        };
        if (status is null) return false;
        await Results.Problem(exception.Message, statusCode: status).ExecuteAsync(context);
        return true;
    }
}
