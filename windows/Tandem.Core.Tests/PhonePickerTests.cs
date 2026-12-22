using AdvancedSharpAdbClient.Models;
using Tandem.Core.Devices;

namespace Tandem.Core.Tests;

public class PhonePickerTests
{
    private static PhoneConnection Phone(string hardwareSerial, string maker = "") => new(null!,
        new DeviceData { Serial = $"adb-{hardwareSerial}._adb-tls-connect._tcp" },
        PhoneInfo.FromProps($"adb-{hardwareSerial}._adb-tls-connect._tcp", new Dictionary<string, string>
        {
            ["ro.serialno"] = hardwareSerial, ["ro.product.manufacturer"] = maker,
        }, hardwareSerial));

    private static readonly PhoneConnection Pad = Phone("pad", "Xiaomi");
    private static readonly PhoneConnection Galaxy = Phone("galaxy", "samsung");

    private DateTime _now = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);
    private PhonePicker Picker(string? wanted) => new(wanted, () => _now);
    private void Wait(double seconds) => _now = _now.AddSeconds(seconds);

    [Fact]
    public void The_phone_used_last_time_wins_whatever_the_order() => Assert.Same(Pad, Picker("pad").Update([Galaxy, Pad]));

    [Fact]
    public void Without_a_preference_the_first_connected_phone_is_used_at_once() =>
        Assert.Same(Galaxy, Picker(null).Update([Galaxy, Pad]));

    [Fact]
    public void A_short_drop_does_not_switch_phones_even_after_hours_of_use()
    {
        var picker = Picker("pad");
        Assert.Same(Pad, picker.Update([Pad, Galaxy]));
        Wait(3 * 3600);
        Assert.Null(picker.Update([Galaxy])); // Wi-Fi drops...
        Assert.InRange(picker.AskAgainIn!.Value.TotalSeconds, 29, 30);
        Wait(4);
        Assert.Same(Pad, picker.Update([Galaxy, Pad])); // ...and is back
        Wait(3600);
        Assert.Null(picker.Update([Galaxy])); // a new drop gets the full wait again
        Assert.InRange(picker.AskAgainIn!.Value.TotalSeconds, 29, 30);
    }

    [Fact]
    public void When_a_phone_stays_away_the_other_one_is_used_and_kept()
    {
        var picker = Picker("pad");
        Assert.Null(picker.Update([Galaxy]));
        Wait(31);
        Assert.Same(Galaxy, picker.Update([Galaxy]));
        // The tablet coming back doesn't interrupt what the user is doing now.
        Assert.Same(Galaxy, picker.Update([Pad, Galaxy]));
        Assert.Equal("galaxy", picker.Wanted);
    }

    [Fact]
    public void A_phone_the_user_picked_is_waited_for_until_it_comes_and_then_is_like_any_other()
    {
        var picker = Picker("galaxy");
        Assert.Same(Galaxy, picker.Update([Galaxy]));
        picker.Choose("pad");
        Assert.Null(picker.Update([Galaxy]));
        Assert.Null(picker.AskAgainIn);
        Wait(3600);
        Assert.Null(picker.Update([Galaxy]));
        Assert.Same(Pad, picker.Update([Galaxy, Pad]));
        Assert.Null(picker.Update([Galaxy]));
        Assert.NotNull(picker.AskAgainIn);
    }

    [Fact]
    public void Forgetting_the_phone_being_waited_for_uses_what_is_connected()
    {
        var picker = Picker("galaxy");
        picker.Choose("pad");
        Assert.Null(picker.Update([Galaxy]));
        picker.Forget("pad");
        Assert.Same(Galaxy, picker.Update([Galaxy]));
    }

    [Fact]
    public void Nothing_connected_means_waiting()
    {
        var picker = Picker("pad");
        Assert.Null(picker.Update([]));
        Assert.Null(picker.AskAgainIn);
    }

    [Fact]
    public void Adding_finds_the_new_phone_not_one_that_was_already_there_or_just_came_back()
    {
        static bool Samsung(PhoneConnection p) => p.Info.Manufacturer == "Samsung";
        var none = new HashSet<string>();

        // Brand new, with the tablet connected all along.
        Assert.Same(Galaxy, PhonePicker.FindAdded([Pad, Galaxy], new HashSet<string> { "pad" }, new HashSet<string> { "pad" }, Samsung));
        // Used with Tandem before: it connects by itself as soon as Wireless debugging is on.
        Assert.Same(Galaxy, PhonePicker.FindAdded([Galaxy], none, new HashSet<string> { "pad", "galaxy" }, Samsung));
        // The tablet reconnects while the user is adding a Samsung.
        Assert.Null(PhonePicker.FindAdded([Pad], none, new HashSet<string> { "pad", "galaxy" }, Samsung));
    }
}
