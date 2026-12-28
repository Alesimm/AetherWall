using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;

namespace AetherWall.Core;

public static class IpcCommands
{
    public const string Ping = "ping";
    public const string Reload = "reload";
    public const string Status = "status";
    public const string SetPaused = "set-paused";
    public const string Shutdown = "shutdown";
}

/// <summary>
/// Length-prefixed JSON framing over a per-user named pipe (<see cref="PipeOptions.CurrentUserOnly"/>).
/// AOT-compatible (uses <see cref="CoreJsonContext"/>, zero reflection).
/// </summary>
public static class IpcFraming
{
    private const int MaxPayloadBytes = 64 * 1024;

    public static async Task WriteAsync<T>(Stream stream, T message, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, typeInfo);
        if (payload.Length > MaxPayloadBytes)
        {
            throw new InvalidOperationException($"IPC payload too large ({payload.Length} bytes).");
        }

        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<T?> ReadAsync<T>(Stream stream, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false))
        {
            return default;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxPayloadBytes)
        {
            return default;
        }

        var payload = new byte[length];
        if (!await ReadExactAsync(stream, payload, ct).ConfigureAwait(false))
        {
            return default;
        }

        return JsonSerializer.Deserialize(payload, typeInfo);
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }
}

/// <summary>Client used by the UI (or tests) to send commands to the running engine.</summary>
public static class IpcClient
{
    public static async Task<IpcResponse?> SendAsync(IpcRequest request, string? pipeName = null, int timeoutMs = 400, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName ?? AppPaths.PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeoutMs, cts.Token).ConfigureAwait(false);
            await IpcFraming.WriteAsync(pipe, request, CoreJsonContext.Default.IpcRequest, cts.Token).ConfigureAwait(false);
            return await IpcFraming.ReadAsync(pipe, CoreJsonContext.Default.IpcResponse, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Per-user named pipe server hosted inside the engine process.</summary>
public sealed class IpcServer : IDisposable
{
    private readonly string _pipeName;
    private readonly Func<IpcRequest, IpcResponse> _handler;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public IpcServer(string pipeName, Func<IpcRequest, IpcResponse> handler)
    {
        _pipeName = pipeName;
        _handler = handler;
        _loop = Task.Run(() => AcceptLoopAsync(_stop.Token));
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _loop.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch (AggregateException)
        {
        }

        _stop.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);

                // Un cliente que conecta y no envía nada no puede bloquear a los demás.
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readCts.CancelAfter(TimeSpan.FromSeconds(2));
                var request = await IpcFraming.ReadAsync(pipe, CoreJsonContext.Default.IpcRequest, readCts.Token).ConfigureAwait(false);
                if (request is not null)
                {
                    var response = _handler(request);
                    using var writeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
                    await IpcFraming.WriteAsync(pipe, response, CoreJsonContext.Default.IpcResponse, writeCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // Un mensaje mal formado o un fallo del manejador no puede tumbar el servidor.
            catch (Exception)
            {
                // Se descarta esta conexión y se sigue atendiendo.
                await Task.Delay(20, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning restore CA1031
        }
    }
}
