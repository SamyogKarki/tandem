using Tandem.Core.Calls;

namespace Tandem.Core.Tests;

public class CallTests
{
    [Fact]
    public void Messages_survive_the_pipe_one_per_line()
    {
        var call = new FromCallHost(Call: new CallInfo("{1-2}", CallStatus.Ringing, "आमा \"home\"\n", "+977 1-555", SoundOnPc: true, Muted: false, Outgoing: false));
        var line = CallProtocol.Write(call);
        Assert.DoesNotContain('\n', line);
        Assert.Equal(call, CallProtocol.Read<FromCallHost>(line));

        Assert.Equal(CallLink.TakenByAnotherApp, CallProtocol.Read<FromCallHost>(CallProtocol.Write(new FromCallHost(Link: CallLink.TakenByAnotherApp)))!.Link);
        Assert.Equal(new ToCallHost(CallCommand.Answer, "{1-2}"), CallProtocol.Read<ToCallHost>(CallProtocol.Write(new ToCallHost(CallCommand.Answer, "{1-2}"))));
        Assert.Equal("Galaxy A04e", CallProtocol.Read<FromCallHost>(CallProtocol.Write(new FromCallHost(Phones: [new CallPhone("id", "Galaxy A04e", "0011aabbccdd")])))!.Phones![0].Name);
    }

    /// <summary>Both sides send their first message before either reads (28 December 2026: calls hung forever on this).</summary>
    [Fact]
    public async Task Both_sides_can_speak_first()
    {
        var name = "tandem-test-" + Guid.NewGuid().ToString("N");
        await using var tandem = CallPipe.CreateServer(name);
        await using var host = CallPipe.CreateClient(name);
        await Task.WhenAll(tandem.WaitForConnectionAsync(), host.ConnectAsync(5000)).WaitAsync(TimeSpan.FromSeconds(10));

        var toHost = new StreamWriter(tandem) { AutoFlush = true };
        var toTandem = new StreamWriter(host) { AutoFlush = true };
        var use = CallProtocol.Write(new ToCallHost(CallCommand.Use, "phone"));
        var phones = CallProtocol.Write(new FromCallHost(Phones: [new CallPhone("phone", "Galaxy A04e", null)]));
        await toTandem.WriteLineAsync(phones).WaitAsync(TimeSpan.FromSeconds(5));
        await toHost.WriteLineAsync(use).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(use, await new StreamReader(host).ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(phones, await new StreamReader(tandem).ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"command\":\"somethingNew\"}")]
    public void Unknown_lines_are_ignored(string line) => Assert.Null(CallProtocol.Read<ToCallHost>(line));

    [Theory]
    [InlineData(26300, 10251, true)] // the PC this was found on: KB5143579, 10 December
    [InlineData(26300, 10248, true)]
    [InlineData(26200, 10250, true)]
    [InlineData(26300, 10253, false)] // fixed
    [InlineData(26300, 9000, false)] // before the bug
    [InlineData(22631, 10251, false)] // another Windows 11 version
    public void The_december_2026_bluetooth_bug_is_recognised(int build, int revision, bool affected) =>
        Assert.Equal(affected, WindowsCallBug.Affects(build, revision));
}
