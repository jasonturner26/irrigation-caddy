using System.Net;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace IrrigationCaddy.Tests;

/// <summary>
/// Stands in for the controller's web server and copies the odd behaviour seen on firmware 2.0.197,
/// which docs/irrigation-caddy-protocol.md describes.
/// </summary>
public sealed class FakeCaddy(TimeProvider time) : HttpMessageHandler
{
    private const int Zones = 9;

    private sealed class Run(int program, List<(int Zone, int Minutes)> zones, DateTimeOffset start)
    {
        public int Program => program;
        public List<(int Zone, int Minutes)> Zones => zones;
        public DateTimeOffset Start { get; set; } = start;
        public int[] Minutes { get; } = [.. Enumerable.Range(1, FakeCaddy.Zones).Select(z => zones.FirstOrDefault(r => r.Zone == z).Minutes)];
        public int SecondsLeft(DateTimeOffset now) => (int)(Start.AddMinutes(zones[0].Minutes) - now).TotalSeconds;
    }

    private readonly Lock _gate = new();
    private readonly SortedDictionary<int, Run> _runs = [];
    private readonly Dictionary<int, Dictionary<string, string>> _programs = Enumerable.Range(1, 3).ToDictionary(n => n, _ => new Dictionary<string, string>
    {
        ["allowRun"] = "no",
        ["everyNDays"] = "0",
        ["stHr0"] = "6",
        ["stMin0"] = "0",
        ["merid0"] = "am",
    });
    private int _statusReads;

    public bool Enabled { get; set; } = true;
    public bool SensorInUse { get; set; }
    public bool SensorWet { get; set; } = true;
    public bool SensorOpen { get; set; }
    public bool MasterValve { get; set; } = true;
    public int LongestRun { get; private set; } = 60;
    public bool Down { get; set; }
    /// <summary>Answers "done" to manual runs and does nothing.</summary>
    public bool IgnoresManualRuns { get; set; }
    /// <summary>Sends a web page in place of data this many times.</summary>
    public int WrongPages { get; set; }
    public TimeSpan ClockError { get; set; }
    public List<string> Commands { get; } = [];

    /// <summary>True if water would be flowing, now or as soon as the controller is on and dry.</summary>
    public bool HasAnythingPending { get { lock (_gate) { DropFinished(); return _runs.Count > 0; } } }

    public void StartOwnProgram(int number, params (int Zone, int Minutes)[] zones)
    {
        lock (_gate) _runs[number] = new Run(number, [.. zones], time.GetUtcNow());
    }

    /// <summary>Someone presses stop on the controller's own page.</summary>
    public void StopByHand() { lock (_gate) _runs.Clear(); }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException("No route to host");
        var path = request.RequestUri!.AbsolutePath;
        var form = request.Content is null ? [] : QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(ct)).ToDictionary(p => p.Key, p => p.Value.ToString());
        lock (_gate)
        {
            if (request.Method == HttpMethod.Get && WrongPages > 0) { WrongPages--; return Answer("<!DOCTYPE html><html></html>"); }
            DropFinished();
            var query = QueryHelpers.ParseQuery(request.RequestUri.Query);
            if (request.Method == HttpMethod.Post) Commands.Add(path);
            return (request.Method.Method, path) switch
            {
                ("GET", "/status.json") => Answer(Status()),
                ("GET", "/dateTime.json") => Answer(Clock()),
                ("GET", "/js/settingsVarsDyn.js") => Answer($"var sv = {{\r\n\ticVersion : 'ICEthS1-2.0.197',\r\n\tmaxZones : 9,\r\n\tzNames : [\"Lawn\",\"  odd   na\"me \",\"\",\"\",\"\",\"\",\"\",\"\",\"\"],\r\n\tmaxZRunTime : {LongestRun},\r\n\tuseSensor1 : {(SensorInUse ? 1 : 0)},\r\n\tisSensor1Open : {(SensorOpen ? 1 : 0)},\r\n\tuseMaster : {(MasterValve ? 1 : 0)},\r\n\tisAuth : 0\r\n\r\n}}"),
                ("GET", "/js/indexVarsDyn.js") => Answer(Program(int.Parse(query["program"]!))),
                ("POST", "/program.htm") => Answer(SaveOrRun(form)),
                ("POST", "/stopSprinklers.htm") => Answer(Stop(form["stop"])),
                ("POST", "/runSprinklers.htm") => Answer(On()),
                ("POST", "/saveOSettings.htm") => Answer(SaveOptions(form)),
                ("POST", "/setClock.htm") => Answer(SetClock(form)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }
    }

    private bool Paused => !Enabled || (SensorInUse && SensorWet);

    private string Status()
    {
        var visible = Paused ? [] : _runs.Values.ToList();
        // With two runs active, the status shows them in turns.
        var run = visible.Count == 0 ? null : visible[_statusReads++ / 2 % visible.Count];
        var zones = run is null ? "" : ",\"zones\":[" + string.Join(',', run.Minutes.Select((m, i) =>
            $"{{\"isRun\":{(m == 0 || run.Zones.Any(z => z.Zone == i + 1) ? "true" : "false")},\"hr\":{m / 60},\"min\":{m % 60}}}")) + "]";
        return $"{{\"zoneNumber\":{run?.Zones[0].Zone ?? 0},\"progNumber\":{run?.Program ?? 0},\"allowRun\":{Bool(Enabled)},\"running\":{Bool(run is not null)}," +
            $"\"useCloud\":false,\"cloudConn\":\"ok\",\"useSensor1\":{Bool(SensorInUse)},\"isRaining\":{Bool(SensorWet)}," +
            $"\"zoneSecLeft\":{run?.SecondsLeft(time.GetUtcNow()) ?? 0},\"progSecLeft\":0,\"maxZones\":9,\"zoneLog\":[]{zones}}}";
    }

    private string SaveOrRun(Dictionary<string, string> form)
    {
        var number = int.Parse(form["pgmNum"]);
        var zones = Enumerable.Range(1, Zones)
            .Select(z => (z, int.Parse(form.GetValueOrDefault($"z{z}durHr", "0")) * 60 + int.Parse(form.GetValueOrDefault($"z{z}durMin", "0"))))
            .Where(z => z.Item2 > 0).ToList();
        if (number == 4)
        {
            if (IgnoresManualRuns) return "done";
            _runs.Remove(4);
            if (zones.Count > 0) _runs[4] = new Run(4, zones, time.GetUtcNow()); // also while off or wet
        }
        else
        {
            _programs[number] = form;
            if (form["allowRun"] == "no") _runs.Remove(number);
        }
        return "done";
    }

    private string Stop(string what)
    {
        if (what == "off") Enabled = false;
        else if (!Paused && _runs.Count == 1) Next(_runs.Values.Single()); // with two active, it does nothing useful
        return "";
    }

    private string On()
    {
        Enabled = true;
        return " ";
    }

    private void Next(Run run)
    {
        run.Zones.RemoveAt(0);
        run.Start = time.GetUtcNow();
        if (run.Zones.Count == 0) _runs.Remove(run.Program);
    }

    private void DropFinished()
    {
        foreach (var run in _runs.Values.ToList())
            while (run.Zones.Count > 0 && run.SecondsLeft(time.GetUtcNow()) <= 0)
            {
                var end = run.Start.AddMinutes(run.Zones[0].Minutes);
                Next(run);
                run.Start = end;
            }
    }

    private string Program(int number)
    {
        var form = _programs[number];
        string Get(string key, string other = "0") => form.GetValueOrDefault(key, other);
        var days = string.Join(',', new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" }.Select(d => Get("day_" + d)));
        string Slots(Func<int, string> value) => string.Join(',', Enumerable.Range(0, 5).Select(value));
        var durations = string.Join(',', Enumerable.Range(1, Zones).Select(z => $"{{hr:{Get($"z{z}durHr")}, min:{Get($"z{z}durMin")}}}"));
        return $"var iv = {{\r\n\tprogNumber : '{number}',\r\n\tprogAllowRun : {(Get("allowRun") == "yes" ? 1 : 0)},\r\n\tdays : [{days}],\r\n" +
            $"\tprogStartTimeHr : [{Slots(i => Get($"stHr{i}", "12"))}],\r\n\tprogStartTimeMin : [{Slots(i => Get($"stMin{i}"))}],\r\n" +
            $"\tisAM : [{Slots(i => Get($"merid{i}", "am") == "am" ? "1" : "0")}],\r\n\tzNames : [\"Lawn\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"],\r\n" +
            $"\tmaxZRunTime : 60,\r\n\tmaxZones : 9,\r\n\tzDur : [{durations}],\r\n\teveryNDays : {Get("everyNDays")},\r\n\tevenOdd : {Get("evenodd", "2")},\r\n" +
            $"\tmaxProgs : 3,\r\n\tstartTimesStatus : [{string.Join(", ", Enumerable.Range(1, 4).Select(i => Get($"stStat{i}")))}]\r\n}}\r\n";
    }

    private string Clock()
    {
        var now = time.GetUtcNow().UtcDateTime + ClockError;
        return $"{{\"hr\":{now.Hour},\"min\":{now.Minute},\"sec\":{now.Second},\"day\":{(int)now.DayOfWeek + 1},\"date\":{now.Day},\"month\":{now.Month},\"year\":{now.Year - 2000}}}";
    }

    private string SetClock(Dictionary<string, string> f)
    {
        int V(string key) => int.Parse(f[key]);
        ClockError = new DateTime(2000 + V("year"), V("month"), V("date"), V("hr"), V("min"), V("sec")) - time.GetUtcNow().UtcDateTime;
        return "The time has been updated";
    }

    private string SaveOptions(Dictionary<string, string> f)
    {
        (MasterValve, SensorInUse, SensorOpen) = (f.ContainsKey("useMaster"), f.ContainsKey("useSensor1"), f.ContainsKey("isS1Open"));
        LongestRun = int.Parse(f.GetValueOrDefault("maxZRunTime", "0"));
        return "<html></html>";
    }

    private static string Bool(bool value) => value ? "true" : "false";
    private static HttpResponseMessage Answer(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/html") };
}
