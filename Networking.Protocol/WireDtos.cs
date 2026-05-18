namespace Networking.Protocol;

public static class MessageTypes
{
    public const string Join = "join";
    public const string JoinOk = "join_ok";
    public const string Chat = "chat";
    public const string Image = "image";
    public const string UserJoined = "user_joined";
    public const string UserLeft = "user_left";
    public const string UserList = "user_list";
    public const string Error = "error";
}

public sealed class WireMessage
{
    public string Type { get; set; } = "";

    public string? ClientId { get; set; }
    public string? Username { get; set; }
    public string? AvatarBase64 { get; set; }
    public string? Text { get; set; }
    public string? ImageMime { get; set; }
    public string? ImageBase64 { get; set; }
    /// <summary>Tên file trong thư mục images/ trên server (broadcast + lịch sử), không dùng base64.</summary>
    public string? ImageFileName { get; set; }
    public List<WireUser>? Users { get; set; }
    public List<WireHistoryItem>? History { get; set; }
    public long? Ts { get; set; }
    public string? Error { get; set; }
}

public sealed class WireUser
{
    public string Id { get; set; } = "";
    public string Username { get; set; } = "";
    public string? AvatarBase64 { get; set; }
}

public sealed class WireHistoryItem
{
    public string Kind { get; set; } = "";
    public string? ClientId { get; set; }
    public string? Username { get; set; }
    public string? AvatarBase64 { get; set; }
    public string? Text { get; set; }
    public string? ImageMime { get; set; }
    public string? ImageBase64 { get; set; }
    public string? ImageFileName { get; set; }
    public long Ts { get; set; }
}
