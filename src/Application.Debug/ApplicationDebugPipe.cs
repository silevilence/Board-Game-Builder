using System.Text;
using System.Text.Json;

namespace BoardGame.AppRuntime;

// Keep the API 1 newline framing. The snapshot is UTF-8 JSON with base64 files.
// Its budget follows the on-disk snapshot reader, independently of control messages.
internal sealed class ApplicationDebugPipe(Stream pipe, int startLimit = 256 * 1024 * 1024)
{
    private readonly byte[] buffer = new byte[32 * 1024];
    private int offset, end;

    public async Task<ApplicationDebugStart> ReadStart(CancellationToken cancellation = default)
    {
        using var frame = new Frame(this, startLimit);
        return await JsonSerializer.DeserializeAsync<ApplicationDebugStart>(
            frame, ApplicationDebugProtocol.Json, cancellation)
            ?? throw new InvalidDataException("Missing debug handshake");
    }

    public async Task WriteStart(ApplicationDebugStart start, CancellationToken cancellation = default)
    {
        using var frame = new Frame(this, startLimit);
        await JsonSerializer.SerializeAsync(frame, start, ApplicationDebugProtocol.Json, cancellation);
        await pipe.WriteAsync("\n"u8.ToArray(), cancellation);
        await pipe.FlushAsync(cancellation);
    }

    public async Task<string> ReadCommand(CancellationToken cancellation = default)
    {
        using var reader = new StreamReader(new Frame(this, ApplicationDebugProtocol.MaxLine), Encoding.UTF8);
        return (await reader.ReadToEndAsync(cancellation)).TrimEnd('\r');
    }

    // A frame ends at LF, not at pipe shutdown. Retain any bytes read from the
    // next command, even when the sender wrote both messages in the same block.
    private sealed class Frame(ApplicationDebugPipe owner, int limit) : Stream
    {
        private bool complete;
        private int remaining = limit;
        private void Charge(int bytes)
        {
            if (bytes > remaining) throw new InvalidDataException("Application debug message too large");
            remaining -= bytes;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellation = default)
        {
            if (complete || destination.IsEmpty) return 0;
            cancellation.ThrowIfCancellationRequested();
            if (owner.offset == owner.end)
            {
                owner.offset = 0;
                owner.end = await owner.Transport.ReadAsync(owner.buffer, cancellation);
                if (owner.end == 0) throw new EndOfStreamException("Application debug process disconnected");
            }
            var bytes = owner.buffer.AsMemory(owner.offset, Math.Min(owner.end - owner.offset, destination.Length));
            int newline = bytes.Span.IndexOf((byte)'\n');
            complete = newline >= 0;
            int length = complete ? newline : bytes.Length;
            Charge(length);
            bytes[..length].CopyTo(destination);
            owner.offset += length + (complete ? 1 : 0);
            return length;
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellation = default)
        {
            Charge(data.Length);
            return owner.Transport.WriteAsync(data, cancellation);
        }

        // Disposing one message must leave the shared transport open.
        public override bool CanRead => owner.Transport.CanRead;
        public override bool CanWrite => owner.Transport.CanWrite;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => owner.Transport.Flush();
        public override Task FlushAsync(CancellationToken cancellation) => owner.Transport.FlushAsync(cancellation);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private Stream Transport => pipe;
}
