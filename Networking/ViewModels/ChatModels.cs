using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Networking.ViewModels;

public sealed class ChatLineVm
{
    public bool IsSystem { get; init; }
    public bool IsMine { get; init; }
    public string? Username { get; init; }
    public string? Text { get; init; }
    public BitmapImage? Avatar { get; init; }
    public bool HasImage { get; init; }
    public BitmapImage? InlineImage { get; init; }
    public string? SentTime { get; init; }

    public bool HasText => !string.IsNullOrWhiteSpace(Text);

    public bool HasAvatar => Avatar != null;

    public bool HasSentTime => !string.IsNullOrWhiteSpace(SentTime);

    public string InitialLetter
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Username))
                return "?";
            var t = Username.Trim();
            return char.ToUpperInvariant(t[0]).ToString();
        }
    }

    public HorizontalAlignment BubbleAlignment => IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public HorizontalAlignment MetaAlignment => IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public Brush BubbleBackground => IsMine ? MineBubbleBackground : OtherBubbleBackground;

    public Brush BubbleBorderBrush => IsMine ? MineBubbleBorderBrush : OtherBubbleBorderBrush;

    public Brush BubbleTextBrush => IsMine ? MineBubbleTextBrush : OtherBubbleTextBrush;

    private static readonly Brush MineBubbleBackground = new SolidColorBrush(Color.FromRgb(220, 252, 231));
    private static readonly Brush MineBubbleBorderBrush = new SolidColorBrush(Color.FromRgb(187, 247, 208));
    private static readonly Brush MineBubbleTextBrush = new SolidColorBrush(Color.FromRgb(20, 83, 45));
    private static readonly Brush OtherBubbleBackground = new SolidColorBrush(Color.FromRgb(241, 245, 249));
    private static readonly Brush OtherBubbleBorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240));
    private static readonly Brush OtherBubbleTextBrush = new SolidColorBrush(Color.FromRgb(15, 23, 42));
}

public sealed class OnlineUserVm
{
    public string Id { get; init; } = "";
    public string Username { get; init; } = "";
    public BitmapImage? Avatar { get; init; }

    public bool HasAvatar => Avatar != null;

    public string InitialLetter
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Username))
                return "?";
            var t = Username.Trim();
            return char.ToUpperInvariant(t[0]).ToString();
        }
    }
}
