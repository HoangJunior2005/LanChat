using System.Text.Json;
using System.Text.Json.Serialization;
using Networking.Protocol;

namespace Networking.Server;

internal static class HistoryPersistence
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal static string HistoryFilePath =>
        Path.Combine(AppContext.BaseDirectory, "lanchat_history.json");

    internal static List<WireHistoryItem> Load(int maxItems)
    {
        try
        {
            if (!File.Exists(HistoryFilePath))
                return new List<WireHistoryItem>();
            var json = File.ReadAllText(HistoryFilePath);
            if (string.IsNullOrWhiteSpace(json))
                return new List<WireHistoryItem>();
            var list = JsonSerializer.Deserialize<List<WireHistoryItem>>(json, Json);
            if (list == null)
                return new List<WireHistoryItem>();
            foreach (var it in list)
                StripHeavyFields(it);
            while (list.Count > maxItems)
                list.RemoveAt(0);
            return list;
        }
        catch
        {
            return new List<WireHistoryItem>();
        }
    }

    /// <summary>Gọi khi đang giữ <paramref name="historyLock"/>.</summary>
    internal static void SaveUnderLock(List<WireHistoryItem> list)
    {
        try
        {
            var lightList = list.Select(CloneLight).ToList();
            var json = JsonSerializer.Serialize(lightList, Json);
            File.WriteAllText(HistoryFilePath, json);
        }
        catch
        {
            /* bỏ qua lỗi ghi đĩa */
        }
    }

    private static void StripHeavyFields(WireHistoryItem item)
    {
        if (item.AvatarBase64?.Length > 80_000)
            item.AvatarBase64 = null;
        item.ImageBase64 = null;
        if (item.Kind == "image" && string.IsNullOrWhiteSpace(item.Text))
            item.Text = "[Đã gửi ảnh]";
    }

    private static WireHistoryItem CloneLight(WireHistoryItem item) => new()
    {
        Kind = item.Kind,
        ClientId = item.ClientId,
        Username = item.Username,
        AvatarBase64 = item.AvatarBase64?.Length <= 80_000 ? item.AvatarBase64 : null,
        Text = item.Text,
        ImageMime = item.ImageMime,
        ImageFileName = item.ImageFileName,
        Ts = item.Ts
    };
}
