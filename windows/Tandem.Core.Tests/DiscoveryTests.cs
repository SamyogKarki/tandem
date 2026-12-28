using System.Buffers.Binary;
using System.Text;
using Tandem.Core.Adb;

namespace Tandem.Core.Tests;

public class DiscoveryTests
{
    /// <summary>An answer as Android sends it: PTR, then SRV and TXT, with the names compressed.</summary>
    private static byte[] Answer(string instance, string type, ushort port)
    {
        var b = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 2 };
        void U16(int v) => b.AddRange([(byte)(v >> 8), (byte)v]);
        void Label(string s) { var u = Encoding.UTF8.GetBytes(s); b.Add((byte)u.Length); b.AddRange(u); }
        void Record(int t, Action data)
        {
            U16(t); U16(0x8001); b.AddRange([0, 0, 0, 120]);
            var at = b.Count; U16(0); data();
            BinaryPrimitives.WriteUInt16BigEndian(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(b)[at..], (ushort)(b.Count - at - 2));
        }
        var typeAt = b.Count;
        Label(type.Split('.')[0]); Label(type.Split('.')[1]); Label("local"); b.Add(0);
        var instanceAt = 0;
        Record(12, () => { instanceAt = b.Count; Label(instance); U16(0xC000 | typeAt); });
        U16(0xC000 | instanceAt); Record(33, () => { U16(0); U16(0); U16(port); Label("Android_7OHK731A"); Label("local"); b.Add(0); });
        U16(0xC000 | instanceAt); Record(16, () => Label("v=ADB_SECURE_SERVICE_VERSION"));
        return [.. b];
    }

    [Fact]
    public void Reads_a_phones_answer_and_uses_the_address_it_came_from()
    {
        var found = DnsMessage.ReadServices(Answer("adb-9d397901-NZFVkZ (2)", MdnsService.ConnectType, 35163), "192.168.1.90");
        Assert.Equal(new MdnsService("adb-9d397901-NZFVkZ (2)", MdnsService.ConnectType, "192.168.1.90", 35163), Assert.Single(found));
        Assert.True(found[0].IsPhone("9d397901"));
        Assert.Equal("192.168.1.90:35163", found[0].Endpoint);
    }

    [Fact]
    public void Only_a_known_phones_wireless_debugging_counts()
    {
        Assert.False(new MdnsService("adb-9d397901-NZFVkZ", MdnsService.ConnectType, "h", 1).IsPhone("9d3979"));
        Assert.False(new MdnsService("adb-9d397901-NZFVkZ", MdnsService.PairingType, "h", 1).IsPhone("9d397901"));
        Assert.False(new MdnsService("adb-202305005750", "_adb._tcp", "h", 1).IsPhone("202305005750")); // a TV box on the same network
        Assert.False(new MdnsService("adb--x", MdnsService.ConnectType, "h", 1).IsPhone(""));
    }

    [Fact]
    public void Broken_answers_and_other_peoples_questions_give_nothing()
    {
        var good = Answer("adb-9d397901-NZFVkZ", MdnsService.ConnectType, 35163);
        for (var length = 0; length < good.Length; length++) DnsMessage.ReadServices(good.AsSpan(0, length), "h"); // must not throw
        Assert.Empty(DnsMessage.ReadServices(DnsMessage.Query([MdnsService.ConnectType]), "h"));
        byte[] loop = [0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12];
        Assert.Empty(DnsMessage.ReadServices(loop, "h"));
    }

    [Fact]
    public void Questions_ask_for_a_direct_answer()
    {
        var q = DnsMessage.Query([MdnsService.ConnectType, MdnsService.PairingType]);
        Assert.Equal(2, q[5]);
        Assert.Equal([0, 12, 0x80, 1], q[^4..]);
    }
}
