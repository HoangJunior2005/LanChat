using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Networking.Protocol;
using Networking.Server;

const int Port = 6767;
const int ImageHttpPort = 6768;
const int MaxHistory = 400;
const int MaxAvatarBase64Chars = 80_000;
const int MaxHistoryImageBase64Bytes = 40 * 1024 * 1024;

var imagesDir = Path.Combine(AppContext.BaseDirectory, "images");
Directory.CreateDirectory(imagesDir);

using var imageHttp = new ImageHttpServer(imagesDir);
var httpBindHosts = new List<string> { "127.0.0.1", "localhost" };
foreach (var a in GetLocalIPv4())
{
    if (!httpBindHosts.Contains(a, StringComparer.OrdinalIgnoreCase))
        httpBindHosts.Add(a);
}
imageHttp.Start(ImageHttpPort, httpBindHosts);

var listener = new TcpListener(IPAddress.Any, Port);
listener.Start();

Log($"LAN Chat Server — TCP port {Port}");
foreach (var addr in GetLocalIPv4())
    Log($"Listen on LAN: {addr}:{Port} ");
Log("Waiting for clients… (Ctrl+C to stop)");

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var sessions = new ConcurrentDictionary<string, ClientSession>();
var historyLock = new object();
var history = HistoryPersistence.Load(MaxHistory);
if (history.Count > 0)
    Log($"Loading history chat: ");

try
{
    while (!cts.Token.IsCancellationRequested)
    {
        var tcp = await listener.AcceptTcpClientAsync(cts.Token).ConfigureAwait(false);
        _ = Task.Run(() => HandleClientAsync(tcp, sessions, history, historyLock, imagesDir, cts.Token), cts.Token);
    }
}
catch (OperationCanceledException) { }
finally
{
    listener.Stop();
    foreach (var kv in sessions)
        kv.Value.Dispose();
    lock (historyLock)
        HistoryPersistence.SaveUnderLock(history);
    Log("Server stopped.");
}

static void Log(string line) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}");

static string TruncateForLog(string s, int max)
{
    if (s.Length <= max)
        return s;
    return s[..max] + "…";
}

static string ExtFromMime(string mime) => mime.ToLowerInvariant() switch
{
    "image/png" or "image/x-png" => ".png",
    "image/jpeg" or "image/jpg" => ".jpg",
    "image/gif" => ".gif",
    "image/webp" => ".webp",
    _ => ".bin"
};

static IEnumerable<string> GetLocalIPv4()
{
    foreach (var ni in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
        if (ni.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ni))
            yield return ni.ToString();
}

static string? TrimAvatar(string? avatarBase64)
{
    if (string.IsNullOrWhiteSpace(avatarBase64))
        return null;
    return avatarBase64.Length <= MaxAvatarBase64Chars ? avatarBase64 : null;
}

static void AppendHistory(List<WireHistoryItem> list, object historyLock, WireHistoryItem item)
{
    lock (historyLock)
    {
        list.Add(item);
        while (list.Count > MaxHistory)
            list.RemoveAt(0);
        TrimHistoryImageFallbacks(list);
        HistoryPersistence.SaveUnderLock(list);
    }
}

static void TrimHistoryImageFallbacks(List<WireHistoryItem> list)
{
    var usedBytes = 0;
    for (var i = list.Count - 1; i >= 0; i--)
    {
        if (list[i].Kind != "image" || string.IsNullOrWhiteSpace(list[i].ImageBase64))
            continue;

        var estimatedBytes = list[i].ImageBase64!.Length * 3 / 4;
        if (usedBytes + estimatedBytes > MaxHistoryImageBase64Bytes)
        {
            list[i].ImageBase64 = null;
            continue;
        }

        usedBytes += estimatedBytes;
    }
}

static List<WireHistoryItem> SnapshotHistory(
    List<WireHistoryItem> list,
    object historyLock,
    string imagesDir,
    ConcurrentDictionary<string, ClientSession> sessions)
{
    lock (historyLock)
    {
        var snap = list.Select(CloneHistoryItem).ToList();
        HydrateHistoryAvatars(snap, sessions);
        HydrateRecentHistoryImages(snap, imagesDir);
        return snap;
    }
}

static void HydrateRecentHistoryImages(List<WireHistoryItem> list, string imagesDir)
{
    var usedBytes = list
        .Where(i => i.Kind == "image" && !string.IsNullOrWhiteSpace(i.ImageBase64))
        .Sum(i => i.ImageBase64!.Length * 3 / 4);
    var fullImagesDir = Path.GetFullPath(imagesDir);
    for (var i = list.Count - 1; i >= 0; i--)
    {
        var item = list[i];
        if (item.Kind != "image" || !string.IsNullOrWhiteSpace(item.ImageBase64) || string.IsNullOrWhiteSpace(item.ImageFileName))
            continue;

        var fileName = item.ImageFileName;
        if (fileName.Contains("..", StringComparison.Ordinal) || fileName.IndexOfAny(['/', '\\']) >= 0)
            continue;

        var path = Path.GetFullPath(Path.Combine(fullImagesDir, fileName));
        if (!path.StartsWith(fullImagesDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            continue;

        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0 || bytes.Length > 5 * 1024 * 1024)
            continue;
        if (usedBytes + bytes.Length > MaxHistoryImageBase64Bytes)
            continue;

        item.ImageBase64 = Convert.ToBase64String(bytes);
        usedBytes += bytes.Length;
    }
}

static void HydrateHistoryAvatars(List<WireHistoryItem> list, ConcurrentDictionary<string, ClientSession> sessions)
{
    var avatarsByName = sessions.Values
        .Where(s => !string.IsNullOrWhiteSpace(s.AvatarBase64))
        .GroupBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.Last().AvatarBase64, StringComparer.OrdinalIgnoreCase);

    foreach (var item in list)
    {
        if (!string.IsNullOrWhiteSpace(item.AvatarBase64) || string.IsNullOrWhiteSpace(item.Username))
            continue;
        if (avatarsByName.TryGetValue(item.Username, out var avatar))
            item.AvatarBase64 = avatar;
    }
}

static WireHistoryItem CloneHistoryItem(WireHistoryItem item) => new()
{
    Kind = item.Kind,
    ClientId = item.ClientId,
    Username = item.Username,
    AvatarBase64 = item.AvatarBase64,
    Text = item.Text,
    ImageMime = item.ImageMime,
    ImageBase64 = item.ImageBase64,
    ImageFileName = item.ImageFileName,
    Ts = item.Ts
};

static List<WireUser> BuildUserList(ConcurrentDictionary<string, ClientSession> sessions)
{
    return sessions.Values
        .OrderBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
        .Select(s => new WireUser { Id = s.Id, Username = s.Username, AvatarBase64 = s.AvatarBase64 })
        .ToList();
}

static async Task BroadcastExceptAsync(
    ConcurrentDictionary<string, ClientSession> sessions,
    string? exceptId,
    WireMessage msg,
    CancellationToken ct)
{
    foreach (var kv in sessions)
    {
        if (exceptId != null && kv.Key == exceptId)
            continue;
        try
        {
            await kv.Value.SendAsync(msg, ct).ConfigureAwait(false);
        }
        catch
        {
            /* session loop will clean */
        }
    }
}

static async Task BroadcastAllAsync(
    ConcurrentDictionary<string, ClientSession> sessions,
    WireMessage msg,
    CancellationToken ct)
{
    foreach (var kv in sessions)
    {
        try
        {
            await kv.Value.SendAsync(msg, ct).ConfigureAwait(false);
        }
        catch { }
    }
}

static async Task HandleClientAsync(
    TcpClient tcp,
    ConcurrentDictionary<string, ClientSession> sessions,
    List<WireHistoryItem> history,
    object historyLock,
    string imagesDir,
    CancellationToken serverCt)
{
    using (tcp)
    {
    var remote = tcp.Client.RemoteEndPoint?.ToString() ?? "?";
    ClientSession? session = null;
    try
    {
        tcp.NoDelay = true;
        var stream = tcp.GetStream();

        var first = await MessageFraming.ReadMessageAsync(stream, serverCt).ConfigureAwait(false);
        if (first is not { Type: MessageTypes.Join } || string.IsNullOrWhiteSpace(first.Username))
        {
            await MessageFraming.WriteMessageAsync(stream, new WireMessage
            {
                Type = MessageTypes.Error,
                Error = "First message must be join with username."
            }, serverCt).ConfigureAwait(false);
            Log($"Rejected {remote}: invalid join.");
            return;
        }

        var username = first.Username.Trim();
        if (username.Length > 64)
            username = username[..64];

        session = new ClientSession(stream, username, TrimAvatar(first.AvatarBase64));
        if (!sessions.TryAdd(session.Id, session))
        {
            session.Dispose();
            await MessageFraming.WriteMessageAsync(stream, new WireMessage
            {
                Type = MessageTypes.Error,
                Error = "Could not register session."
            }, serverCt).ConfigureAwait(false);
            return;
        }

        Log($"CONNECT {username} ({session.Id[..8]}…) from {remote} — online: {sessions.Count}");

        var joinTs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        AppendHistory(history, historyLock, new WireHistoryItem
        {
            Kind = "join",
            ClientId = session.Id,
            Username = username,
            AvatarBase64 = session.AvatarBase64,
            Ts = joinTs
        });

        var snap = SnapshotHistory(history, historyLock, imagesDir, sessions);
        var users = BuildUserList(sessions);

        await session.SendAsync(new WireMessage
        {
            Type = MessageTypes.JoinOk,
            ClientId = session.Id,
            Username = username,
            History = snap,
            Users = users,
            Ts = joinTs
        }, serverCt).ConfigureAwait(false);

        await BroadcastExceptAsync(sessions, session.Id, new WireMessage
        {
            Type = MessageTypes.UserJoined,
            ClientId = session.Id,
            Username = username,
            AvatarBase64 = session.AvatarBase64,
            Ts = joinTs
        }, serverCt).ConfigureAwait(false);

        await BroadcastExceptAsync(sessions, session.Id, new WireMessage
        {
            Type = MessageTypes.UserList,
            Users = BuildUserList(sessions),
            Ts = joinTs
        }, serverCt).ConfigureAwait(false);

        while (!serverCt.IsCancellationRequested)
        {
            var msg = await MessageFraming.ReadMessageAsync(stream, serverCt).ConfigureAwait(false);
            if (msg == null)
                break;

            switch (msg.Type)
            {
                case MessageTypes.Chat:
                {
                    var text = (msg.Text ?? "").Trim();
                    if (text.Length == 0)
                        break;
                    if (text.Length > 8000)
                        text = text[..8000];
                    var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    AppendHistory(history, historyLock, new WireHistoryItem
                    {
                        Kind = "chat",
                        ClientId = session.Id,
                        Username = session.Username,
                        AvatarBase64 = session.AvatarBase64,
                        Text = text,
                        Ts = ts
                    });
                    Log($"CHAT [{session.Username}]: {TruncateForLog(text, 240)}");
                    await BroadcastAllAsync(sessions, new WireMessage
                    {
                        Type = MessageTypes.Chat,
                        ClientId = session.Id,
                        Username = session.Username,
                        AvatarBase64 = session.AvatarBase64,
                        Text = text,
                        Ts = ts
                    }, serverCt).ConfigureAwait(false);
                    break;
                }
                case MessageTypes.Image:
                {
                    var b64 = msg.ImageBase64;
                    if (string.IsNullOrEmpty(b64))
                        break;
                    byte[] raw;
                    try
                    {
                        raw = Convert.FromBase64String(b64);
                    }
                    catch
                    {
                        Log($"IMAGE reject [{session.Username}]: base64 không hợp lệ");
                        break;
                    }
                    if (raw.Length == 0 || raw.Length > 5 * 1024 * 1024)
                    {
                        Log($"IMAGE reject [{session.Username}]: kích thước {raw.Length} bytes");
                        break;
                    }
                    var mime = string.IsNullOrWhiteSpace(msg.ImageMime) ? "image/png" : msg.ImageMime.Trim();
                    var ext = ExtFromMime(mime);
                    var fileName = $"{Guid.NewGuid():N}{ext}";
                    var dest = Path.Combine(imagesDir, fileName);
                    await File.WriteAllBytesAsync(dest, raw, serverCt).ConfigureAwait(false);
                    var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    AppendHistory(history, historyLock, new WireHistoryItem
                    {
                        Kind = "image",
                        ClientId = session.Id,
                        Username = session.Username,
                        AvatarBase64 = session.AvatarBase64,
                        Text = "[Đã gửi ảnh]",
                        ImageMime = mime,
                        ImageBase64 = b64,
                        ImageFileName = fileName,
                        Ts = ts
                    });
                    Log($"IMAGE [{session.Username}] → lưu {fileName} ({raw.Length} bytes)");
                    await BroadcastAllAsync(sessions, new WireMessage
                    {
                        Type = MessageTypes.Image,
                        ClientId = session.Id,
                        Username = session.Username,
                        AvatarBase64 = session.AvatarBase64,
                        ImageMime = mime,
                        ImageBase64 = b64,
                        ImageFileName = fileName,
                        Ts = ts
                    }, serverCt).ConfigureAwait(false);
                    break;
                }
                default:
                    break;
            }
        }
    }
    catch (Exception ex) when (ex is IOException or EndOfStreamException or OperationCanceledException or ObjectDisposedException)
    {
        /* normal disconnect */
    }
    catch (Exception ex)
    {
        Log($"Error from {remote}: {ex.Message}");
    }
    finally
    {
        if (session != null && sessions.TryRemove(session.Id, out _))
        {
            session.Dispose();
            var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Log($"DISCONNECT {session.Username} ({session.Id[..8]}…) — online: {sessions.Count}");
            AppendHistory(history, historyLock, new WireHistoryItem
            {
                Kind = "leave",
                ClientId = session.Id,
                Username = session.Username,
                Ts = ts
            });
            try
            {
                await BroadcastAllAsync(sessions, new WireMessage
                {
                    Type = MessageTypes.UserLeft,
                    ClientId = session.Id,
                    Username = session.Username,
                    Ts = ts
                }, serverCt).ConfigureAwait(false);
                await BroadcastAllAsync(sessions, new WireMessage
                {
                    Type = MessageTypes.UserList,
                    Users = BuildUserList(sessions),
                    Ts = ts
                }, serverCt).ConfigureAwait(false);
            }
            catch { }
        }
    }
    }
}

sealed class ClientSession
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Stream _stream;

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Username { get; }
    public string? AvatarBase64 { get; }

    public ClientSession(Stream stream, string username, string? avatarBase64)
    {
        _stream = stream;
        Username = username;
        AvatarBase64 = string.IsNullOrWhiteSpace(avatarBase64) ? null : avatarBase64;
    }

    public async Task SendAsync(WireMessage msg, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await MessageFraming.WriteMessageAsync(_stream, msg, ct).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public void Dispose()
    {
        _sendLock.Dispose();
        try { _stream.Close(); } catch { }
    }
}
