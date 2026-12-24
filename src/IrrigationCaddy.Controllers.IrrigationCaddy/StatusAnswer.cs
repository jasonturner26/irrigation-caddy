namespace IrrigationCaddy.Controllers.IrrigationCaddy;

internal sealed record StatusAnswer(
    int ZoneNumber, int ProgNumber, bool AllowRun, bool Running, bool UseSensor1, bool IsRaining,
    int ZoneSecLeft, int MaxZones, StatusZone[]? Zones);

internal sealed record StatusZone(bool IsRun, int Hr, int Min)
{
    public int Minutes => Hr * 60 + Min;
}

internal sealed record ClockAnswer(int Hr, int Min, int Sec, int Date, int Month, int Year);
