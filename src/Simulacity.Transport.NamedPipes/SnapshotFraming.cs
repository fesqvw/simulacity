using System.Buffers.Binary;
using System.Text.Json;
using Simulacity.Contracts;

namespace Simulacity.Transport.NamedPipes;

/// <summary>
/// Writes and reads snapshots on a stream: a 4-byte little-endian length, then the snapshot as UTF-8 JSON.
/// </summary>
/// <remarks>
/// What gets sent, and in this format, is decided in decision 0010.
/// </remarks>
internal static class SnapshotFraming
{
    private const int HeaderBytes = sizeof(int);
    private const int MaxPayloadBytes = 64 * 1024 * 1024;

    /// <summary>Turns a snapshot into a frame.</summary>
    /// <exception cref="InvalidDataException">
    /// The snapshot can't be sent: it's bigger than a reader accepts, or holds a number that JSON can't.
    /// </exception>
    public static byte[] Encode(SimulationSnapshot snapshot)
    {
        byte[] payload;
        try
        {
            payload = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        }
        catch (ArgumentException e)
        {
            throw new InvalidDataException($"The snapshot can't be written as JSON: {e.Message}", e);
        }

        if (payload.Length > MaxPayloadBytes)
        {
            throw new InvalidDataException(
                $"The snapshot is {payload.Length / (1024 * 1024)} MiB, over the limit of {MaxPayloadBytes / (1024 * 1024)} MiB.");
        }

        byte[] frame = new byte[HeaderBytes + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, HeaderBytes);
        return frame;
    }

    public static async Task WriteAsync(Stream stream, byte[] frame, CancellationToken cancellationToken)
    {
        // One write per frame, so a frame is either sent whole or the connection is dropped.
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the next snapshot, or returns null when the other end has closed the stream.</summary>
    /// <exception cref="InvalidDataException">The data on the stream isn't a valid frame.</exception>
    public static async Task<SimulationSnapshot?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderBytes];
        if (!await TryReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxPayloadBytes)
        {
            throw new InvalidDataException($"Invalid snapshot frame length: {length}.");
        }

        byte[] payload = new byte[length];
        if (!await TryReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<SimulationSnapshot>(payload)
                ?? throw new InvalidDataException("Snapshot frame contained null.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("Snapshot frame is not valid JSON.", e);
        }
    }

    private static async Task<bool> TryReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }
}
