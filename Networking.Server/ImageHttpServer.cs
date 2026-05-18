using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>Phục vụ GET /images/{tên file} từ thư mục images/ (cổng riêng, tránh nhét base64 vào JSON chat).</summary>
internal sealed class ImageHttpServer : IDisposable
{
    private readonly string _imagesDir;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public ImageHttpServer(string imagesDir)
    {
        _imagesDir = Path.GetFullPath(imagesDir);
    }

    public void Start(int port, IEnumerable<string> bindHostnames)
    {
        Directory.CreateDirectory(_imagesDir);

        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        _cts = new CancellationTokenSource();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                if (_listener == null)
                    break;
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (client != null)
                _ = Task.Run(() => HandleRequestAsync(client, ct), ct);
        }
    }

    private async Task HandleRequestAsync(TcpClient client, CancellationToken ct)
    {
        await using var stream = client.GetStream();
        using (client)
        {
        try
        {
            var requestLine = await ReadRequestLineAsync(stream, ct).ConfigureAwait(false);
            if (requestLine == null)
                return;

            var parts = requestLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !string.Equals(parts[0], "GET", StringComparison.OrdinalIgnoreCase))
            {
                await WriteEmptyResponseAsync(stream, 405, "Method Not Allowed", ct).ConfigureAwait(false);
                return;
            }

            var path = Uri.TryCreate(parts[1], UriKind.RelativeOrAbsolute, out var uri)
                ? (uri.IsAbsoluteUri ? uri.AbsolutePath : uri.OriginalString.Split('?', 2)[0])
                : "";
            path = Uri.UnescapeDataString(path);

            if (!path.StartsWith("/images/", StringComparison.OrdinalIgnoreCase))
            {
                await WriteEmptyResponseAsync(stream, 404, "Not Found", ct).ConfigureAwait(false);
                return;
            }

            var name = path["/images/".Length..];
            if (name.Length == 0 || name.Contains("..", StringComparison.Ordinal) || name.IndexOfAny(['/', '\\']) >= 0)
            {
                await WriteEmptyResponseAsync(stream, 400, "Bad Request", ct).ConfigureAwait(false);
                return;
            }

            if (!IsAllowedFileName(name))
            {
                await WriteEmptyResponseAsync(stream, 400, "Bad Request", ct).ConfigureAwait(false);
                return;
            }

            var fullPath = Path.GetFullPath(Path.Combine(_imagesDir, name));
            if (!fullPath.StartsWith(_imagesDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                await WriteEmptyResponseAsync(stream, 404, "Not Found", ct).ConfigureAwait(false);
                return;
            }

            var bytes = File.ReadAllBytes(fullPath);
            var headers = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\n" +
                $"Content-Type: {MimeFromExtension(Path.GetExtension(fullPath))}\r\n" +
                $"Content-Length: {bytes.Length}\r\n" +
                "Connection: close\r\n" +
                "\r\n");
            await stream.WriteAsync(headers, ct).ConfigureAwait(false);
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        }
        catch
        {
            try { await WriteEmptyResponseAsync(stream, 500, "Internal Server Error", ct).ConfigureAwait(false); } catch { }
        }
        }
    }

    private static async Task<string?> ReadRequestLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var used = 0;

        while (used < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(used, 1), ct).ConfigureAwait(false);
            if (read == 0)
                return null;
            used += read;
            if (used >= 2 && buffer[used - 2] == '\r' && buffer[used - 1] == '\n')
                return Encoding.ASCII.GetString(buffer, 0, used - 2);
        }

        return null;
    }

    private static async Task WriteEmptyResponseAsync(NetworkStream stream, int statusCode, string reason, CancellationToken ct)
    {
        var bytes = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {statusCode} {reason}\r\n" +
            "Content-Length: 0\r\n" +
            "Connection: close\r\n" +
            "\r\n");
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    private static bool IsAllowedFileName(string name)
    {
        if (name.Length > 200)
            return false;
        foreach (var c in name)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
                continue;
            return false;
        }
        return true;
    }

    private static string MimeFromExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        _ => "application/octet-stream"
    };

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _cts?.Dispose();
    }
}
