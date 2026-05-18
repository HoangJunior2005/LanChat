using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Networking;

internal static class ImageCodec
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    internal static Uri? BuildImageHttpBaseUri(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;
        try
        {
            return new UriBuilder(Uri.UriSchemeHttp, host.Trim(), port, "/").Uri;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Ảnh trong khung chat: ưu tiên tải qua HTTP từ server (images/tên file), fallback base64.</summary>
    internal static BitmapImage? FromChatInline(Uri? httpBase, string? imageFileName, string? legacyBase64)
    {
        if (!string.IsNullOrEmpty(imageFileName) && httpBase != null)
        {
            try
            {
                var uri = new Uri(httpBase, "images/" + imageFileName);
                var bytes = Http.GetByteArrayAsync(uri).GetAwaiter().GetResult();
                return FromBytes(bytes);
            }
            catch
            {
                return FromBase64(legacyBase64);
            }
        }

        return FromBase64(legacyBase64);
    }

    private static BitmapImage? FromBytes(byte[] bytes)
    {
        if (bytes.Length == 0)
            return null;
        try
        {
            var ms = new MemoryStream(bytes, writable: false);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }

    internal static BitmapImage? FromBase64(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
            return null;
        try
        {
            return FromBytes(Convert.FromBase64String(base64));
        }
        catch
        {
            return null;
        }
    }

    internal static (string mime, string base64)? FromFile(string path, int maxBytes)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0 || bytes.Length > maxBytes)
            return null;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var mime = ext switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
        return (mime, Convert.ToBase64String(bytes));
    }

    internal static (string mime, string base64)? FromAvatarFile(string path, int maxBytes)
    {
        try
        {
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.UriSource = new Uri(path, UriKind.Absolute);
            source.DecodePixelWidth = 160;
            source.DecodePixelHeight = 160;
            source.EndInit();
            source.Freeze();

            var side = Math.Min(source.PixelWidth, source.PixelHeight);
            if (side <= 0)
                return null;

            var cropped = new CroppedBitmap(
                source,
                new Int32Rect((source.PixelWidth - side) / 2, (source.PixelHeight - side) / 2, side, side));

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawImage(cropped, new Rect(0, 0, 96, 96));

            var resized = new RenderTargetBitmap(96, 96, 96, 96, PixelFormats.Pbgra32);
            resized.Render(visual);

            for (var quality = 85; quality >= 45; quality -= 10)
            {
                var encoded = EncodeJpeg(resized, quality);
                if (encoded.Length <= maxBytes)
                    return ("image/jpeg", Convert.ToBase64String(encoded));
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static byte[] EncodeJpeg(BitmapSource source, int quality)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
