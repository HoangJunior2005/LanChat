using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using Networking.Protocol;
using Networking.ViewModels;

namespace Networking;

public partial class MainWindow : Window
{
    private const int ServerPort = 6767;
    private const int ImageHttpPort = 6768;
    private const int MaxImageBytes = 3 * 1024 * 1024;
    private const int MaxAvatarBytes = 256 * 1024;
    private static readonly Brush ConnectButtonBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74));
    private static readonly Brush ConnectButtonBorderBrush = new SolidColorBrush(Color.FromRgb(21, 128, 61));
    private static readonly Brush DisconnectButtonBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
    private static readonly Brush DisconnectButtonBorderBrush = new SolidColorBrush(Color.FromRgb(185, 28, 28));

    private readonly ObservableCollection<ChatLineVm> _chatLines = new();
    private readonly ObservableCollection<OnlineUserVm> _onlineUsers = new();

    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private CancellationTokenSource? _readCts;
    private Task? _receiveTask;
    private string? _selfClientId;
    private string? _avatarBase64;
    private bool _connected;
    private Uri? _imageHttpBase;

    public MainWindow()
    {
        InitializeComponent();

        if (DesignerProperties.GetIsInDesignMode(this))
            return;

        ChatList.ItemTemplate = CreateChatLineTemplate();
        ChatList.ItemsSource = _chatLines;
        OnlineList.ItemsSource = _onlineUsers;
        _chatLines.CollectionChanged += (_, _) =>
            Dispatcher.BeginInvoke(() => ChatScroll.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Background);
        UpdateConnectUi();
    }

    private void UpdateConnectUi()
    {
        ConnectBtn.Content = _connected ? "Ngắt kết nối" : "Kết nối";
        ConnectBtn.Background = _connected ? DisconnectButtonBrush : ConnectButtonBrush;
        ConnectBtn.BorderBrush = _connected ? DisconnectButtonBorderBrush : ConnectButtonBorderBrush;
        UsernameBox.IsEnabled = !_connected;
        ServerIpBox.IsEnabled = !_connected;
        PickAvatarBtn.IsEnabled = !_connected;
        SendBtn.IsEnabled = _connected;
        ChatInputBox.IsEnabled = _connected;
        EmoteBtn.IsEnabled = _connected;
        AttachImageBtn.IsEnabled = _connected;
    }

    private DataTemplate CreateChatLineTemplate()
    {
        var boolToVis = (IValueConverter)Resources["BoolToVis"];
        var invBoolToVis = (IValueConverter)Resources["InvBoolToVis"];

        var root = new FrameworkElementFactory(typeof(Grid));
        root.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 8, 0, 8));

        var systemText = new FrameworkElementFactory(typeof(TextBlock));
        systemText.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatLineVm.Text)));
        systemText.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.IsSystem)) { Converter = boolToVis });
        systemText.SetValue(TextBlock.FontStyleProperty, FontStyles.Italic);
        systemText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(107, 114, 128)));
        systemText.SetValue(TextBlock.FontSizeProperty, 12.0);
        systemText.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        systemText.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 4));
        root.AppendChild(systemText);

        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.IsSystem)) { Converter = invBoolToVis });
        row.SetBinding(FrameworkElement.HorizontalAlignmentProperty, new Binding(nameof(ChatLineVm.BubbleAlignment)));
        row.SetValue(DockPanel.LastChildFillProperty, true);
        row.SetValue(FrameworkElement.MaxWidthProperty, 600.0);
        root.AppendChild(row);

        row.AppendChild(CreateAvatarFactory(Dock.Left, new Thickness(0, 0, 10, 0), nameof(ChatLineVm.IsMine), invBoolToVis));
        row.AppendChild(CreateAvatarFactory(Dock.Right, new Thickness(10, 0, 0, 0), nameof(ChatLineVm.IsMine), boolToVis));

        var content = new FrameworkElementFactory(typeof(StackPanel));
        content.SetBinding(FrameworkElement.HorizontalAlignmentProperty, new Binding(nameof(ChatLineVm.BubbleAlignment)));
        row.AppendChild(content);

        var username = new FrameworkElementFactory(typeof(TextBlock));
        username.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatLineVm.Username)));
        username.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.IsMine)) { Converter = invBoolToVis });
        username.SetValue(TextBlock.FontSizeProperty, 12.0);
        username.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        username.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 0, 4));
        username.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(51, 65, 85)));
        username.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        content.AppendChild(username);

        var bubble = new FrameworkElementFactory(typeof(Border));
        bubble.SetBinding(Border.BackgroundProperty, new Binding(nameof(ChatLineVm.BubbleBackground)));
        bubble.SetBinding(Border.BorderBrushProperty, new Binding(nameof(ChatLineVm.BubbleBorderBrush)));
        bubble.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        bubble.SetValue(Border.PaddingProperty, new Thickness(12, 10, 12, 10));
        bubble.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        content.AppendChild(bubble);

        var bubbleContent = new FrameworkElementFactory(typeof(StackPanel));
        bubble.AppendChild(bubbleContent);

        var message = new FrameworkElementFactory(typeof(TextBlock));
        message.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatLineVm.Text)));
        message.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ChatLineVm.BubbleTextBrush)));
        message.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.HasText)) { Converter = boolToVis });
        message.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        message.SetValue(TextBlock.FontSizeProperty, 14.0);
        bubbleContent.AppendChild(message);

        var imageFrame = new FrameworkElementFactory(typeof(Border));
        imageFrame.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.HasImage)) { Converter = boolToVis });
        imageFrame.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        imageFrame.SetValue(UIElement.ClipToBoundsProperty, true);
        imageFrame.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 5, 0, 0));
        bubbleContent.AppendChild(imageFrame);

        var inlineImage = new FrameworkElementFactory(typeof(Image));
        inlineImage.SetBinding(Image.SourceProperty, new Binding(nameof(ChatLineVm.InlineImage)));
        inlineImage.SetValue(FrameworkElement.MaxHeightProperty, 300.0);
        inlineImage.SetValue(Image.StretchProperty, Stretch.Uniform);
        imageFrame.AppendChild(inlineImage);

        var time = new FrameworkElementFactory(typeof(TextBlock));
        time.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatLineVm.SentTime)));
        time.SetBinding(FrameworkElement.HorizontalAlignmentProperty, new Binding(nameof(ChatLineVm.BubbleAlignment)));
        time.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.HasSentTime)) { Converter = boolToVis });
        time.SetValue(TextBlock.FontSizeProperty, 10.0);
        time.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 4, 4, 0));
        time.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(148, 163, 184)));
        content.AppendChild(time);

        return new DataTemplate(typeof(ChatLineVm)) { VisualTree = root };
    }

    private static FrameworkElementFactory CreateAvatarFactory(
        Dock dock,
        Thickness margin,
        string visibilityPath,
        IValueConverter visibilityConverter)
    {
        var avatar = new FrameworkElementFactory(typeof(Grid));
        avatar.SetValue(DockPanel.DockProperty, dock);
        avatar.SetValue(FrameworkElement.WidthProperty, 38.0);
        avatar.SetValue(FrameworkElement.HeightProperty, 38.0);
        avatar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        avatar.SetValue(FrameworkElement.MarginProperty, margin);
        avatar.SetBinding(UIElement.VisibilityProperty, new Binding(visibilityPath) { Converter = visibilityConverter });

        var background = new FrameworkElementFactory(typeof(Ellipse));
        background.SetValue(Shape.FillProperty, new SolidColorBrush(Color.FromRgb(248, 250, 252)));
        background.SetValue(Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(209, 213, 219)));
        background.SetValue(Shape.StrokeThicknessProperty, 1.0);
        avatar.AppendChild(background);

        var imageFrame = new FrameworkElementFactory(typeof(Border));
        imageFrame.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.HasAvatar)) { Converter = visibilityConverter == null ? null : new BooleanToVisibilityConverter() });
        imageFrame.SetValue(Border.CornerRadiusProperty, new CornerRadius(19));
        imageFrame.SetValue(UIElement.ClipToBoundsProperty, true);
        avatar.AppendChild(imageFrame);

        var image = new FrameworkElementFactory(typeof(Image));
        image.SetBinding(Image.SourceProperty, new Binding(nameof(ChatLineVm.Avatar)));
        image.SetValue(FrameworkElement.WidthProperty, 38.0);
        image.SetValue(FrameworkElement.HeightProperty, 38.0);
        image.SetValue(UIElement.ClipProperty, new EllipseGeometry(new Point(19, 19), 19, 19));
        image.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        imageFrame.AppendChild(image);

        var initial = new FrameworkElementFactory(typeof(TextBlock));
        initial.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatLineVm.InitialLetter)));
        initial.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ChatLineVm.HasAvatar)) { Converter = new InverseBooleanToVisibilityConverter() });
        initial.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        initial.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        initial.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        initial.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(71, 85, 105)));
        avatar.AppendChild(initial);

        return avatar;
    }

    private void PickAvatar_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Ảnh|*.png;*.jpg;*.jpeg;*.gif;*.webp|All files|*.*"
        };
        if (dlg.ShowDialog() != true)
            return;
        var data = ImageCodec.FromAvatarFile(dlg.FileName, MaxAvatarBytes);
        if (data == null)
        {
            MessageBox.Show(this, "Không đọc được ảnh hoặc file quá lớn.", "Ảnh đại diện", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _avatarBase64 = data.Value.base64;
        AvatarPreview.Source = ImageCodec.FromBase64(_avatarBase64);
    }

    private async void ConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_connected)
        {
            await DisconnectAsync();
            return;
        }

        var name = UsernameBox.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, "Nhập tên hiển thị.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var host = ServerIpBox.Text.Trim();
        if (host.Length == 0)
        {
            MessageBox.Show(this, "Nhập IP máy chủ.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            ConnectBtn.IsEnabled = false;
            var tcp = new TcpClient();
            await tcp.ConnectAsync(host, ServerPort).ConfigureAwait(true);
            tcp.NoDelay = true;
            var stream = tcp.GetStream();

            _imageHttpBase = ImageCodec.BuildImageHttpBaseUri(host, ImageHttpPort);

            await MessageFraming.WriteMessageAsync(stream, new WireMessage
            {
                Type = MessageTypes.Join,
                Username = name,
                AvatarBase64 = _avatarBase64
            }).ConfigureAwait(true);

            _tcp = tcp;
            _stream = stream;
            _readCts = new CancellationTokenSource();
            _connected = true;
            UpdateConnectUi();
            _receiveTask = Task.Run(() => ReceiveLoopAsync(_readCts.Token));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không kết nối được: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            await DisconnectAsync(silent: true);
        }
        finally
        {
            ConnectBtn.IsEnabled = true;
        }
    }

    private async Task DisconnectAsync(bool silent = false)
    {
        _connected = false;
        _selfClientId = null;
        _imageHttpBase = null;
        try { _readCts?.Cancel(); } catch { }
        try { _stream?.Close(); } catch { }
        try { _tcp?.Close(); } catch { }
        _stream = null;
        _tcp = null;
        _readCts?.Dispose();
        _readCts = null;
        _receiveTask = null;

        await Dispatcher.InvokeAsync(() =>
        {
            _onlineUsers.Clear();
            if (!silent)
                _chatLines.Add(new ChatLineVm { IsSystem = true, Text = "Đã ngắt kết nối khỏi máy chủ." });
            UpdateConnectUi();
        });
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _stream != null)
            {
                var msg = await MessageFraming.ReadMessageAsync(_stream, ct).ConfigureAwait(false);
                if (msg == null)
                    break;
                await Dispatcher.InvokeAsync(() => HandleMessage(msg));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException) { }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
                MessageBox.Show(this, $"Mất kết nối: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning));
        }
        finally
        {
            if (_connected)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    _chatLines.Add(new ChatLineVm { IsSystem = true, Text = "Mất kết nối tới máy chủ." });
                });
                await DisconnectAsync(silent: true).ConfigureAwait(false);
            }
        }
    }

    private void HandleMessage(WireMessage m)
    {
        switch (m.Type)
        {
            case MessageTypes.Error:
                MessageBox.Show(this, m.Error ?? "Lỗi không xác định.", "Máy chủ", MessageBoxButton.OK, MessageBoxImage.Error);
                _ = DisconnectAsync(silent: true);
                break;
            case MessageTypes.JoinOk:
                _selfClientId = m.ClientId;
                _chatLines.Clear();
                if (m.History != null)
                {
                    foreach (var h in m.History)
                        AppendHistoryLine(h);
                }
                if (m.Users != null)
                    ApplyUserList(m.Users);
                break;
            case MessageTypes.Chat:
                _chatLines.Add(BuildChatLineFromWire(m, isImage: false));
                break;
            case MessageTypes.Image:
                _chatLines.Add(BuildChatLineFromWire(m, isImage: true));
                break;
            case MessageTypes.UserJoined:
                _chatLines.Add(new ChatLineVm
                {
                    IsSystem = true,
                    Text = $"{m.Username} đã tham gia phòng chat."
                });
                break;
            case MessageTypes.UserLeft:
                _chatLines.Add(new ChatLineVm
                {
                    IsSystem = true,
                    Text = $"{m.Username} đã rời phòng chat."
                });
                break;
            case MessageTypes.UserList:
                if (m.Users != null)
                    ApplyUserList(m.Users);
                break;
        }
    }

    private void AppendHistoryLine(WireHistoryItem h)
    {
        switch (h.Kind)
        {
            case "join":
                _chatLines.Add(new ChatLineVm
                {
                    IsSystem = true,
                    Text = $"{h.Username} đã tham gia phòng chat."
                });
                break;
            case "leave":
                _chatLines.Add(new ChatLineVm
                {
                    IsSystem = true,
                    Text = $"{h.Username} đã rời phòng chat."
                });
                break;
            case "chat":
                _chatLines.Add(new ChatLineVm
                {
                    IsSystem = false,
                    IsMine = h.ClientId == _selfClientId,
                    Username = h.Username,
                    Text = h.Text,
                    Avatar = ImageCodec.FromBase64(h.AvatarBase64),
                    SentTime = FormatMessageTime(h.Ts)
                });
                break;
            case "image":
            {
                var inline = ImageCodec.FromChatInline(_imageHttpBase, h.ImageFileName, h.ImageBase64);
                _chatLines.Add(new ChatLineVm
                {
                    IsSystem = false,
                    IsMine = h.ClientId == _selfClientId,
                    Username = h.Username,
                    Text = inline == null && !string.IsNullOrWhiteSpace(h.Text) ? h.Text! : "",
                    Avatar = ImageCodec.FromBase64(h.AvatarBase64),
                    HasImage = inline != null,
                    InlineImage = inline,
                    SentTime = FormatMessageTime(h.Ts)
                });
                break;
            }
        }
    }

    private ChatLineVm BuildChatLineFromWire(WireMessage m, bool isImage)
    {
        var inline = isImage ? ImageCodec.FromChatInline(_imageHttpBase, m.ImageFileName, m.ImageBase64) : null;
        return new ChatLineVm
        {
            IsSystem = false,
            IsMine = m.ClientId == _selfClientId,
            Username = m.Username,
            Text = m.Text ?? "",
            Avatar = ImageCodec.FromBase64(m.AvatarBase64),
            HasImage = isImage && inline != null,
            InlineImage = inline,
            SentTime = FormatMessageTime(m.Ts)
        };
    }

    private static string FormatMessageTime(long? unixMilliseconds)
    {
        var sentAt = unixMilliseconds.HasValue
            ? DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds.Value).LocalDateTime
            : DateTime.Now;
        return sentAt.ToString("HH:mm");
    }

    private void ApplyUserList(IEnumerable<WireUser> users)
    {
        _onlineUsers.Clear();
        foreach (var u in users.OrderBy(x => x.Username, StringComparer.OrdinalIgnoreCase))
        {
            _onlineUsers.Add(new OnlineUserVm
            {
                Id = u.Id,
                Username = u.Username,
                Avatar = ImageCodec.FromBase64(u.AvatarBase64)
            });
        }
    }

    private async void SendBtn_Click(object sender, RoutedEventArgs e) => await SendChatAsync();

    private void ChatInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = SendChatAsync();
        }
    }

    private async Task SendChatAsync()
    {
        if (!_connected || _stream == null)
            return;
        var text = ChatInputBox.Text.Trim();
        if (text.Length == 0)
            return;
        ChatInputBox.Clear();
        try
        {
            await MessageFraming.WriteMessageAsync(_stream, new WireMessage
            {
                Type = MessageTypes.Chat,
                Text = text
            });
        }
        catch
        {
            MessageBox.Show(this, "Gửi tin nhắn thất bại.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void AttachImage_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected || _stream == null)
            return;
        var dlg = new OpenFileDialog { Filter = "Ảnh|*.png;*.jpg;*.jpeg;*.gif;*.webp|All files|*.*" };
        if (dlg.ShowDialog() != true)
            return;
        var data = ImageCodec.FromFile(dlg.FileName, MaxImageBytes);
        if (data == null)
        {
            MessageBox.Show(this, "File ảnh quá lớn hoặc không đọc được.", "Gửi ảnh", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            await MessageFraming.WriteMessageAsync(_stream, new WireMessage
            {
                Type = MessageTypes.Image,
                ImageMime = data.Value.mime,
                ImageBase64 = data.Value.base64
            });
        }
        catch
        {
            MessageBox.Show(this, "Gửi ảnh thất bại.", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void EmoteBtn_Click(object sender, RoutedEventArgs e) => EmotePopup.IsOpen = true;

    private void InsertEmoji_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string s)
            return;
        var tb = ChatInputBox;
        var idx = tb.SelectionStart;
        tb.Text = tb.Text.Insert(idx, s);
        tb.SelectionStart = idx + s.Length;
        tb.Focus();
        EmotePopup.IsOpen = false;
    }

    protected override async void OnClosed(EventArgs e)
    {
        await DisconnectAsync(silent: true);
        base.OnClosed(e);
    }

   
}
