using IrrigationCaddy.Application.Controllers;
using IrrigationCaddy.Application.Watering;
using IrrigationCaddy.Controllers.IrrigationCaddy;
using IrrigationCaddy.Controllers.Simulator;
using Xunit;

namespace IrrigationCaddy.Tests;

public sealed class SimulatorTests : ControllerContract
{
    protected override IIrrigationController Controller => field ??= new SimulatedController(Time);
}

public sealed class IrrigationCaddyTests : ControllerContract
{
    private readonly FakeCaddy _device;
    protected override IrrigationCaddyController Controller { get; }

    public IrrigationCaddyTests()
    {
        _device = new FakeCaddy(Time);
        Controller = new IrrigationCaddyController(new HttpClient(_device) { BaseAddress = new Uri("http://caddy/") }, Time);
    }

    [Fact]
    public async Task Reads_names_even_when_one_is_damaged()
    {
        var info = await Controller.GetInfoAsync(Ct);
        Assert.Equal(("Irrigation Caddy ICEthS1", "2.0.197"), (info.Model, info.Firmware));
        Assert.Equal(["Lawn", "odd na\"me", null], info.ZoneNames.Take(3));
    }

    [Fact]
    public async Task Sends_nothing_while_off_because_it_would_run_later()
    {
        _device.Enabled = false;
        await Assert.ThrowsAsync<ControllerException>(() => Controller.StartAsync([new(1, 10)], Ct));
        Assert.Empty(_device.Commands);
    }

    [Fact]
    public async Task Sends_nothing_while_the_rain_sensor_is_wet()
    {
        _device.SensorInUse = true;
        var e = await Assert.ThrowsAsync<ControllerException>(() => Controller.StartAsync([new(1, 10)], Ct));
        Assert.Equal(ControllerProblem.RainSensorWet, e.Problem);
        Assert.Empty(_device.Commands);
    }

    [Fact]
    public async Task Ignores_the_rain_flag_when_no_sensor_is_in_use() =>
        Assert.False((await Controller.GetStatusAsync(Ct)).RainSensorWet);

    [Fact]
    public async Task Clears_runs_held_back_from_elsewhere_before_switching_on()
    {
        await Controller.StartAsync([new(1, 30)], Ct);
        _device.Enabled = false; // paused behind the app's back
        _device.StartOwnProgram(1, (2, 20), (3, 20));
        await Controller.SetEnabledAsync(true, Ct);
        Assert.False(_device.HasAnythingPending);
    }

    [Fact]
    public async Task Stops_its_own_program_and_a_manual_run_together()
    {
        await Controller.StartAsync([new(1, 30)], Ct);
        _device.StartOwnProgram(1, (2, 20), (3, 20), (4, 20));
        _device.StartOwnProgram(3, (6, 20));
        // Two of its own programs together can't be stopped zone by zone, so finish one first.
        Time.Advance(TimeSpan.FromMinutes(21));
        await Controller.StopAllAsync(Ct);
        Assert.False(_device.HasAnythingPending);
    }

    [Fact]
    public async Task Says_so_when_it_cannot_stop()
    {
        _device.StartOwnProgram(1, (2, 600));
        _device.StartOwnProgram(3, (6, 600));
        var e = await Assert.ThrowsAsync<ControllerException>(() => Controller.StopAllAsync(Ct));
        Assert.Equal(ControllerProblem.DidNotObey, e.Problem);
    }

    [Fact]
    public async Task Reports_a_run_that_was_accepted_but_never_started()
    {
        _device.IgnoresManualRuns = true;
        var e = await Assert.ThrowsAsync<ControllerException>(() => Controller.StartAsync([new(1, 10)], Ct));
        Assert.Equal(ControllerProblem.DidNotObey, e.Problem);
    }

    [Fact]
    public async Task Tells_its_own_programs_from_manual_runs()
    {
        _device.StartOwnProgram(2, (5, 10));
        Assert.Equal(2, (await Controller.GetStatusAsync(Ct)).Active!.ProgramNumber);
    }

    [Fact]
    public async Task Retries_when_it_gets_the_wrong_page()
    {
        _device.WrongPages = 2;
        Assert.True((await Controller.GetStatusAsync(Ct)).Enabled);
        _device.WrongPages = 3;
        var e = await Assert.ThrowsAsync<ControllerException>(() => Controller.GetStatusAsync(Ct));
        Assert.Equal(ControllerProblem.NotRecognised, e.Problem);
    }

    [Fact]
    public async Task Reports_that_it_cannot_be_reached()
    {
        _device.Down = true;
        var e = await Assert.ThrowsAsync<ControllerException>(() => Controller.GetStatusAsync(Ct));
        Assert.Equal(ControllerProblem.Unreachable, e.Problem);
    }

    [Fact]
    public async Task Changes_one_option_and_leaves_the_rest()
    {
        await Controller.SetOptionsAsync(new ControllerOptions(MasterValve: false, RainSensor: true, RainSensorNormallyOpen: true), Ct);
        Assert.Equal((false, true, true, 60), (_device.MasterValve, _device.SensorInUse, _device.SensorOpen, _device.LongestRun));
        await Controller.SetOptionsAsync(new ControllerOptions(MasterValve: true, RainSensor: false, RainSensorNormallyOpen: true), Ct);
        Assert.Equal((true, false, true, 60), (_device.MasterValve, _device.SensorInUse, _device.SensorOpen, _device.LongestRun));
    }

    [Fact]
    public async Task Sets_the_clock()
    {
        _device.ClockError = TimeSpan.FromDays(-51);
        var right = Time.GetUtcNow().UtcDateTime;
        await Controller.SetClockAsync(right, Ct);
        Assert.Equal(right, await Controller.GetClockAsync(Ct), TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData("192.168.1.50", "http://192.168.1.50/")]
    [InlineData(" http://caddy:8080/index.htm ", "http://caddy:8080/")]
    [InlineData("https://caddy.example", "https://caddy.example/")]
    public void Understands_addresses(string typed, string expected) =>
        Assert.Equal(expected, IrrigationCaddyFactory.ParseAddress(typed).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://user:secret@caddy")]
    public void Rejects_other_addresses(string typed) =>
        Assert.Throws<WateringException>(() => IrrigationCaddyFactory.ParseAddress(typed));
}
