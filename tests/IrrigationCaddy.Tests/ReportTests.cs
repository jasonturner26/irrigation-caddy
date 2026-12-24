using System.Net;
using IrrigationCaddy.Application.Reports;
using IrrigationCaddy.Application.Weather;
using IrrigationCaddy.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IrrigationCaddy.Tests;

/// <summary>The clock starts on Monday 1 June 2026 at 12:00 UTC.</summary>
public sealed class ReportTests : AppTests
{
    private MonthlySummary Summary => _app.Services.GetRequiredService<MonthlySummary>();

    private async Task SetUpZones()
    {
        await SetUp();
        await Ok(HttpMethod.Put, "/zones", Enumerable.Range(1, 9).Select(n => new { number = n, name = n == 2 ? "=Beds, \"new\"" : $"Zone {n}", type = "Spray", inUse = true, defaultMinutes = 10, litresPerMinute = n == 1 ? 12.5 : (double?)null }));
    }

    [Fact]
    public async Task Adds_up_water_cost_and_weather()
    {
        await SetUpZones();
        await Ok(HttpMethod.Put, "/location", new { latitude = 48.85, longitude = 2.35 });
        await Ok(HttpMethod.Put, "/water-price", new { waterPrice = 2.0, currency = "cad" });
        await Ok(HttpMethod.Post, "/runs", new { zones = new[] { new { zone = 1, minutes = 4 }, new { zone = 2, minutes = 2 } } });
        await Pass(TimeSpan.FromMinutes(7));
        var report = await Get("/reports?from=2026-05-30&to=2026-06-01");
        Assert.Equal(3, report.GetProperty("days").GetArrayLength());
        Assert.Equal(8, report.GetProperty("days")[2].GetProperty("wind").GetDouble());
        var total = report.GetProperty("total");
        Assert.InRange(total.GetProperty("minutes").GetDouble(), 5.9, 6.2);
        Assert.InRange(total.GetProperty("litres").GetDouble(), 49, 52);
        Assert.InRange(total.GetProperty("cost").GetDouble(), 0.098, 0.104);
        Assert.Equal(1, total.GetProperty("zonesWithoutFlow").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, report.GetProperty("before").ValueKind);

        _time.Advance(TimeSpan.FromDays(3));
        var later = await Get("/reports?from=2026-06-02&to=2026-06-04");
        Assert.Equal(0, later.GetProperty("total").GetProperty("minutes").GetDouble());
        Assert.InRange(later.GetProperty("before").GetProperty("minutes").GetDouble(), 5.9, 6.2);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "/reports?from=2020-01-01&to=2026-06-04")).StatusCode);
    }

    [Fact]
    public async Task Exports_what_a_spreadsheet_can_read_safely()
    {
        await SetUpZones();
        await Ok(HttpMethod.Post, "/runs", Run(2, 1));
        await Pass(TimeSpan.FromMinutes(2));
        var csv = await _client.GetStringAsync("/api/reports/runs.csv?from=2026-06-01&to=2026-06-01", Ct);
        Assert.Equal("Date,Start,Zone,Name,Minutes,Litres,Started by,Result", csv.TrimStart('\uFEFF').Split("\r\n")[0]);
        Assert.Contains(",2,\"'=Beds, \"\"new\"\"\",1,,Ann,Completed", csv);
        Assert.Contains("2026-06-01,1,,", await _client.GetStringAsync("/api/reports/days.csv?from=2026-06-01&to=2026-06-01", Ct));
    }

    [Fact]
    public async Task Sums_up_a_month_once_on_the_first_morning_of_the_next()
    {
        await SetUpZones();
        await Ok(HttpMethod.Put, "/alerts", new { kinds = new[] { "MonthlySummary" } });
        await Summary.TickAsync(Ct); // new app: nothing to tell yet
        await Ok(HttpMethod.Post, "/runs", Run(1, 4));
        await Pass(TimeSpan.FromMinutes(5));
        _time.Advance(new DateTimeOffset(2026, 7, 1, 7, 0, 0, TimeSpan.Zero) - _time.GetUtcNow());
        await Summary.TickAsync(Ct);
        Assert.Empty(_alerts.Sent);
        _time.Advance(TimeSpan.FromHours(1));
        await Summary.TickAsync(Ct);
        await Summary.TickAsync(Ct);
        var alert = await _alerts.WaitForAsync(AlertKind.MonthlySummary);
        Assert.Equal("Your garden in June", alert.Title);
        Assert.StartsWith("4 minutes of watering, 5", alert.Text);
        Assert.Single(_alerts.Sent);
    }
}
