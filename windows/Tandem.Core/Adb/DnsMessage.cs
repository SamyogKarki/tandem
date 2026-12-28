using System.Buffers.Binary;
using System.Text;

namespace Tandem.Core.Adb;

/// <summary>Just enough DNS to ask for services over mDNS and read the answers (RFC 1035, 6762, 6763).</summary>
public static class DnsMessage
{
    private const ushort TypePtr = 12, TypeSrv = 33;
    /// <summary>Class IN with the "answer me directly" bit. Direct answers get through where multicast ones don't.</summary>
    private const ushort ClassInDirect = 0x8001;

    /// <summary>One question per service type, such as "_adb-tls-connect._tcp".</summary>
    public static byte[] Query(IReadOnlyList<string> serviceTypes)
    {
        var message = new List<byte> { 0, 0, 0, 0, 0, (byte)serviceTypes.Count, 0, 0, 0, 0, 0, 0 };
        foreach (var type in serviceTypes)
        {
            foreach (var label in (type + ".local").Split('.'))
            {
                message.Add((byte)label.Length);
                message.AddRange(Encoding.ASCII.GetBytes(label));
            }
            message.AddRange([0, 0, (byte)TypePtr, ClassInDirect >> 8, ClassInDirect & 0xff]);
        }
        return [.. message];
    }

    /// <summary>
    /// The services in an answer. <paramref name="sender"/> becomes their address: it's the one that
    /// demonstrably reaches this PC, unlike some of those a phone lists. Garbage gives an empty list.
    /// </summary>
    public static IReadOnlyList<MdnsService> ReadServices(ReadOnlySpan<byte> message, string sender)
    {
        var services = new List<MdnsService>();
        if (message.Length < 12 || (message[2] & 0x80) == 0) return services; // too short, or a question
        int questions = BinaryPrimitives.ReadUInt16BigEndian(message[4..]);
        var records = BinaryPrimitives.ReadUInt16BigEndian(message[6..]) + BinaryPrimitives.ReadUInt16BigEndian(message[8..]) +
                      BinaryPrimitives.ReadUInt16BigEndian(message[10..]);
        var at = 12;
        for (var i = 0; i < questions; i++)
        {
            if (ReadName(message, ref at) is null) return services;
            at += 4;
        }
        for (var i = 0; i < records; i++)
        {
            if (ReadName(message, ref at) is not { } name || at + 10 > message.Length) return services;
            var type = BinaryPrimitives.ReadUInt16BigEndian(message[at..]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(message[(at + 8)..]);
            at += 10;
            if (at + length > message.Length) return services;
            // SRV: priority, weight, port, host. The name is instance + type, e.g. "adb-9d39 (2)", "_adb-tls-connect", "_tcp", "local".
            if (type == TypeSrv && length >= 6 && name.Count >= 4)
            {
                var port = BinaryPrimitives.ReadUInt16BigEndian(message[(at + 4)..]);
                if (port > 0) services.Add(new MdnsService(string.Join('.', name.Take(name.Count - 3)), $"{name[^3]}.{name[^2]}", sender, port));
            }
            at += length;
        }
        return services;
    }

    private static List<string>? ReadName(ReadOnlySpan<byte> message, ref int at)
    {
        var labels = new List<string>();
        var i = at;
        var jumped = false;
        for (var steps = 0; steps < 128; steps++) // a pointer loop would never end
        {
            if (i >= message.Length) return null;
            int length = message[i];
            if (length == 0)
            {
                if (!jumped) at = i + 1;
                return labels;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (i + 1 >= message.Length) return null;
                if (!jumped) at = i + 2;
                jumped = true;
                i = (length & 0x3F) << 8 | message[i + 1];
                continue;
            }
            if (i + 1 + length > message.Length) return null;
            labels.Add(Encoding.UTF8.GetString(message.Slice(i + 1, length)));
            i += 1 + length;
        }
        return null;
    }
}
