using System.IO.Pipes;

namespace Tandem.Core.Calls;

/// <summary>
/// The pipe between Tandem and its call process. It has buffers on purpose: without them Windows
/// holds every write until the other side reads. Both sides speak first (Tandem names the phone, the
/// call process lists the phones), so they could end up waiting for each other forever.
/// </summary>
public static class CallPipe
{
    private const int Buffer = 64 * 1024;

    /// <summary>The call process lists the phones as soon as it's up. Silent for this long means it's stuck.</summary>
    public static readonly TimeSpan FirstWordLimit = TimeSpan.FromSeconds(20);

    public static NamedPipeServerStream CreateServer(string name) => new(name, PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, Buffer, Buffer);

    public static NamedPipeClientStream CreateClient(string name) =>
        new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
