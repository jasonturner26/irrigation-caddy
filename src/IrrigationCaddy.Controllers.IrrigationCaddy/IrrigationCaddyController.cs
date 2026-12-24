using System.Globalization;
using System.Net;
using System.Text.Json;
using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Domain;

namespace IrrigationCaddy.Controllers.IrrigationCaddy;

/// <summary>
/// Controls an Irrigation Caddy over its web interface. See docs/irrigation-caddy-protocol.md, above all for
/// the ways in which the controller says "done" to commands that it then ignores or carries out much later.
/// </summary>
public sealed class IrrigationCaddyController(HttpClient http, TimeProvider time) : IIrrigationController, IStoresPrograms, IHasClock, IHasOptions
{
    private const int ManualProgram = 4;
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(700);
    private const int VerifyAttempts = 6;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly (DayOfWeek Day, string Field)[] Week =
    [
        (DayOfWeek.Monday, "day_Mon"), (DayOfWeek.Tuesday, "day_Tue"), (DayOfWeek.Wednesday, "day_Wed"),
        (DayOfWeek.Thursday, "day_Thu"), (DayOfWeek.Friday, "day_Fri"), (DayOfWeek.Saturday, "day_Sat"),
        (DayOfWeek.Sunday, "day_Sun"),
    ];

    private int? _zoneCount;

    public int ProgramCount => 3;

    // ---- Reading

    public Task<ControllerInfo> GetInfoAsync(CancellationToken ct = default) => ReadAsync("js/settingsVarsDyn.js", text =>
    {
        var values = ScriptVariables.Parse(text);
        if (!values.Has("icVersion")) throw new FormatException("This isn't an Irrigation Caddy.");
        var version = values.Text("icVersion").Split('-', 2);
        var zones = values.Int("maxZones");
        _zoneCount = zones;
        return new ControllerInfo($"Irrigation Caddy {version[0]}", version.ElementAtOrDefault(1), zones, values.Names("zNames", zones));
    }, ct);

    public async Task<ControllerStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var answer = await ReadAsync("status.json", FromJson<StatusAnswer>, ct);
        _zoneCount = answer.MaxZones;
        ActiveZone? active = null;
        List<ZoneRun> waiting = [];
        if (answer is { Running: true, ZoneNumber: > 0 })
        {
            var zones = answer.Zones ?? [];
            var planned = zones.ElementAtOrDefault(answer.ZoneNumber - 1)?.Minutes * 60 ?? answer.ZoneSecLeft;
            active = new ActiveZone(answer.ZoneNumber, answer.ZoneSecLeft, planned,
                answer.ProgNumber == ManualProgram ? null : answer.ProgNumber);
            for (var i = answer.ZoneNumber; i < zones.Length; i++)
                if (zones[i] is { IsRun: true, Minutes: > 0 } next) waiting.Add(new ZoneRun(i + 1, next.Minutes));
        }
        return new ControllerStatus
        {
            Enabled = answer.AllowRun,
            // The controller reports "raining" whenever no sensor is wired, so this counts only if one is in use.
            RainSensorWet = answer is { UseSensor1: true, IsRaining: true },
            Active = active,
            Waiting = waiting,
        };
    }

    // ---- Watering

    public async Task StartAsync(IReadOnlyList<ZoneRun> zones, CancellationToken ct = default)
    {
        // In both of these cases the controller would answer "done" and start watering much later.
        var before = await GetStatusAsync(ct);
        if (!before.Enabled) throw new ControllerException(ControllerProblem.SwitchedOff, "The controller is switched off.");
        if (before.RainSensorWet) throw new ControllerException(ControllerProblem.RainSensorWet, "The controller's rain sensor is wet, so it won't water.");

        var first = zones.MinBy(z => z.Zone)!;
        var minutes = zones.ToDictionary(z => z.Zone, z => z.Minutes);
        try
        {
            await PostAsync("program.htm", ManualRun(minutes), ct);
            if (await SeesAsync(s => s.Active is { ProgramNumber: null } a && a.Zone == first.Zone && a.PlannedSeconds == first.Minutes * 60, ct)) return;
        }
        catch
        {
            await ClearQuietlyAsync();
            throw;
        }
        await ClearQuietlyAsync();
        throw new ControllerException(ControllerProblem.DidNotObey, "The controller accepted the run but didn't start it. The run was cancelled.");
    }

    public async Task SkipZoneAsync(CancellationToken ct = default)
    {
        var before = (await GetStatusAsync(ct)).Active;
        if (before is null) return;
        await PostAsync("stopSprinklers.htm", [new("stop", "active")], ct);
        if (!await SeesAsync(s => s.Active is null || s.Active.Zone != before.Zone || s.Active.ProgramNumber != before.ProgramNumber, ct))
            throw new ControllerException(ControllerProblem.DidNotObey, "The controller didn't stop the zone.");
    }

    public async Task StopAllAsync(CancellationToken ct = default)
    {
        // Replacing the manual run with an empty one cancels it, including one held back by OFF or by rain.
        await PostAsync("program.htm", ManualRun([]), ct);

        // One of the controller's own programs ignores that and has to be stopped zone by zone. More than one
        // run can be active, and the status then shows them in turns, so go on until it is idle twice running.
        var idle = 0;
        var attempts = (_zoneCount ?? 9) * ProgramCount + VerifyAttempts;
        for (var i = 0; i < attempts; i++)
        {
            await Task.Delay(Settle, time, ct);
            var active = (await GetStatusAsync(ct)).Active;
            if (active is null)
            {
                if (++idle == 2) return;
                continue;
            }
            idle = 0;
            if (active.ProgramNumber is null) await PostAsync("program.htm", ManualRun([]), ct);
            else await PostAsync("stopSprinklers.htm", [new("stop", "active")], ct);
        }
        throw new ControllerException(ControllerProblem.DidNotObey, "The controller is still watering after being told to stop. Check the valves.");
    }

    public async Task SetEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        var now = (await GetStatusAsync(ct)).Enabled;
        if (now == enabled) return;
        if (enabled)
        {
            // Off only pauses: whatever was running or sent meanwhile starts once the controller is on again.
            await PostAsync("program.htm", ManualRun([]), ct);
            await PostAsync("runSprinklers.htm", [new("run", "run")], ct);
            if (!await SeesAsync(s => s.Enabled, ct))
                throw new ControllerException(ControllerProblem.DidNotObey, "The controller didn't switch on.");
            await StopAllAsync(ct);
        }
        else
        {
            await StopAllAsync(ct);
            await PostAsync("stopSprinklers.htm", [new("stop", "off")], ct);
            if (!await SeesAsync(s => !s.Enabled, ct))
                throw new ControllerException(ControllerProblem.DidNotObey, "The controller didn't switch off.");
        }
    }

    // ---- Programs

    public Task<ControllerProgram> GetProgramAsync(int number, CancellationToken ct = default) =>
        ReadAsync($"js/indexVarsDyn.js?program={number}", text =>
        {
            var values = ScriptVariables.Parse(text);
            if (values.Text("progNumber") != number.ToString(CultureInfo.InvariantCulture)) throw new FormatException("The controller sent a different program.");
            var days = values.Ints("days", 7);
            var hours = values.Ints("progStartTimeHr", 5);
            var minutes = values.Ints("progStartTimeMin", 5);
            var am = values.Ints("isAM", 5);
            var on = values.Ints("startTimesStatus", 4);
            return new ControllerProgram
            {
                Number = number,
                Enabled = values.Int("progAllowRun") == 1,
                Days = [.. Week.Where((_, i) => days[i] == 1).Select(d => d.Day)],
                Parity = values.Int("evenOdd") switch { 0 => DayParity.Odd, 1 => DayParity.Even, _ => DayParity.Any },
                EveryNDays = values.Int("everyNDays"),
                StartTimes = [.. Enumerable.Range(0, 5).Where(i => i == 0 || on[i - 1] == 1)
                    .Select(i => new TimeOnly(hours[i] % 12 + (am[i] == 1 ? 0 : 12), Math.Clamp(minutes[i], 0, 59)))],
                ZoneMinutes = values.Minutes("zDur", values.Int("maxZones")),
            };
        }, ct);

    public async Task SaveProgramAsync(ControllerProgram program, CancellationToken ct = default)
    {
        List<KeyValuePair<string, string>> form =
        [
            new("doProgram", "1"),
            new("allowRun", program.Enabled ? "yes" : "no"),
            .. Week.Where(d => program.Days.Contains(d.Day)).Select(d => KeyValuePair.Create(d.Field, "1")),
        ];
        if (program.Parity != DayParity.Any) form.Add(new("evenodd", program.Parity == DayParity.Even ? "1" : "0"));
        form.Add(new("everyNDays", Text(program.EveryNDays)));
        for (var i = 0; i < ControllerProgram.MaxStartTimes; i++)
        {
            var used = i < program.StartTimes.Count;
            var start = used ? program.StartTimes[i] : TimeOnly.MinValue;
            var hour = start.Hour % 12 == 0 ? 12 : start.Hour % 12;
            var half = start.Hour < 12 ? "am" : "pm";
            if (used && i > 0) form.Add(new($"stStat{i}", "1"));
            form.Add(new($"startTime{i}", $"{hour:00}:{start.Minute:00} {half}"));
            form.Add(new($"stHr{i}", Text(hour)));
            form.Add(new($"stMin{i}", Text(start.Minute)));
            form.Add(new($"merid{i}", half));
        }
        AddDurations(form, program.ZoneMinutes);
        form.Add(new("pgmNum", Text(program.Number)));

        await PostAsync("program.htm", form, ct);
        await Task.Delay(Settle, time, ct);
        if (!(await GetProgramAsync(program.Number, ct)).SameAs(program))
            throw new ControllerException(ControllerProblem.DidNotObey, "The controller didn't save the program correctly.");
    }

    // ---- Options

    public async Task<ControllerOptions> GetOptionsAsync(CancellationToken ct = default) => (await ReadOptionsAsync(ct)).Options;

    private Task<(ControllerOptions Options, int LongestRun)> ReadOptionsAsync(CancellationToken ct) => ReadAsync("js/settingsVarsDyn.js", text =>
    {
        var values = ScriptVariables.Parse(text);
        return (new ControllerOptions(values.Int("useMaster") == 1, values.Int("useSensor1") == 1, values.Int("isSensor1Open") == 1), values.Int("maxZRunTime"));
    }, ct);

    public async Task SetOptionsAsync(ControllerOptions options, CancellationToken ct = default)
    {
        // The form holds one setting that the app doesn't change, so it is sent back as it was.
        var before = await ReadOptionsAsync(ct);
        List<KeyValuePair<string, string>> form = [new("maxZRunTime", Text(before.LongestRun))];
        if (options.MasterValve) form.Add(new("useMaster", "1"));
        if (options.RainSensor) form.Add(new("useSensor1", "1"));
        if (options.RainSensorNormallyOpen) form.Add(new("isS1Open", "1"));
        await PostAsync("saveOSettings.htm", form, ct);
        await Task.Delay(Settle, time, ct);
        if (await GetOptionsAsync(ct) != options)
            throw new ControllerException(ControllerProblem.DidNotObey, "The controller didn't save its settings correctly.");
    }

    // ---- Clock

    public async Task<DateTime> GetClockAsync(CancellationToken ct = default) => await ReadAsync("dateTime.json", text =>
    {
        var c = FromJson<ClockAnswer>(text);
        try { return new DateTime(2000 + c.Year, c.Month, c.Date, c.Hr, c.Min, c.Sec); }
        catch (ArgumentOutOfRangeException) { return DateTime.UnixEpoch; } // nonsense, so certainly in need of setting
    }, ct);

    public Task SetClockAsync(DateTime localTime, CancellationToken ct = default) => PostAsync("setClock.htm",
    [
        new("day", Text((int)localTime.DayOfWeek + 1)), new("date", Text(localTime.Day)), new("month", Text(localTime.Month)),
        new("year", Text(localTime.Year - 2000)), new("hr", Text(localTime.Hour)), new("min", Text(localTime.Minute)),
        new("sec", Text(localTime.Second)),
    ], ct);

    // ---- Plumbing

    private List<KeyValuePair<string, string>> ManualRun(Dictionary<int, int> minutesByZone)
    {
        List<KeyValuePair<string, string>> form = [new("doProgram", "1")];
        AddDurations(form, [.. Enumerable.Range(1, _zoneCount ?? 9).Select(z => minutesByZone.GetValueOrDefault(z))]);
        form.Add(new("runNow", "1"));
        form.Add(new("pgmNum", Text(ManualProgram)));
        return form;
    }

    private static void AddDurations(List<KeyValuePair<string, string>> form, IReadOnlyList<int> minutes)
    {
        for (var i = 0; i < minutes.Count; i++)
        {
            form.Add(new($"z{i + 1}durHr", Text(minutes[i] / 60)));
            form.Add(new($"z{i + 1}durMin", Text(minutes[i] % 60)));
        }
    }

    private async Task<bool> SeesAsync(Func<ControllerStatus, bool> expected, CancellationToken ct)
    {
        for (var i = 0; i < VerifyAttempts; i++)
        {
            await Task.Delay(Settle, time, ct);
            if (expected(await GetStatusAsync(ct))) return true;
        }
        return false;
    }

    private async Task ClearQuietlyAsync()
    {
        try { await PostAsync("program.htm", ManualRun([]), CancellationToken.None); }
        catch (ControllerException) { } // the caller is already reporting a failure
    }

    /// <summary>Reads are safe to repeat, and now and then the controller answers with the wrong page.</summary>
    private async Task<T> ReadAsync<T>(string path, Func<string, T> parse, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var stamp = time.GetUtcNow().ToUnixTimeMilliseconds();
                return parse(await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{path}{(path.Contains('?') ? '&' : '?')}time={stamp}"), ct));
            }
            catch (Exception e) when (e is FormatException or JsonException)
            {
                if (attempt == 3) throw new ControllerException(ControllerProblem.NotRecognised, "Something answered at this address, but not like an Irrigation Caddy.", e);
                await Task.Delay(Settle, time, ct);
            }
            catch (ControllerException e) when (e.Problem == ControllerProblem.Unreachable && attempt < 3)
            {
                await Task.Delay(Settle, time, ct);
            }
        }
    }

    private async Task PostAsync(string path, List<KeyValuePair<string, string>> form, CancellationToken ct) =>
        await SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(form) }, ct);

    private async Task<string> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using (request)
            using (var response = await http.SendAsync(request, ct))
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                    throw new ControllerException(ControllerProblem.NotRecognised, "The controller asks for a password. Turn off its Authentication setting first.");
                if (!response.IsSuccessStatusCode)
                    throw new ControllerException(ControllerProblem.Unreachable, $"The controller answered with error {(int)response.StatusCode}.");
                return await response.Content.ReadAsStringAsync(ct);
            }
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ControllerException(ControllerProblem.Unreachable, "The controller isn't answering. Check its power, network cable and address.", e);
        }
    }

    private static T FromJson<T>(string text) => JsonSerializer.Deserialize<T>(text, Json) ?? throw new FormatException("Empty answer.");

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    public void Dispose() => http.Dispose();
}
