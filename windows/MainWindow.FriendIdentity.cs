using System.Text.Json.Nodes;
using MCHarbor.Windows.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace MCHarbor.Windows;

public sealed partial class MainWindow
{
    private bool _updatingFriendSharing;

    private static Uri BundledFriendsEndpoint()
    {
        var services = JsonNode.Parse(File.ReadAllText(Path.Combine(AppPaths.ApplicationDirectory, "Assets", "Services.json")));
        return FriendsClient.ParseEndpoint(services?["friends"]?.GetValue<string>() ?? "");
    }

    private void FriendIdentity_Click(object sender, RoutedEventArgs e)
    {
        if (_friends is null && string.IsNullOrWhiteSpace(FriendNickname.Text))
            FriendNickname.Text = WelcomeDisplayName;
        ToggleFriendDisclosure(FriendIdentityBody, FriendIdentityHeader, FriendIdentityChevron);
    }

    private void FriendService_Click(object sender, RoutedEventArgs e) =>
        ToggleFriendDisclosure(FriendServiceSettings, FriendServiceHeader, FriendServiceChevron);

    private void ToggleFriendDisclosure(FrameworkElement body, Button header, TextBlock chevron)
    {
        var open = body.Visibility != Visibility.Visible;
        body.Visibility = VisibleWhen(open);
        chevron.Text = open ? "⌃" : "⌄";
        AutomationProperties.SetItemStatus(header, open ? "已展开" : "已收起");
        FriendIdentityCard.InvalidateMeasure();
        QueueGlassCardsRefresh();
    }

    private void UpdateFriendIdentityControls(bool syncSharing = true)
    {
        var me = _friends?.Me;
        var connected = me is not null;
        FriendIdentityHeaderText.Text = connected ? "同步与共享设置" : "创建或恢复好友身份";
        FriendIdentityLabel.Text = me is null ? "" : $"{me.Name} · 好友码 {me.Code}";
        FriendSignInForm.Visibility = VisibleWhen(!connected);
        FriendSyncSettings.Visibility = FriendActions.Visibility = VisibleWhen(connected);

        if (syncSharing)
        {
            _updatingFriendSharing = true;
            FriendPlaySharing.IsOn = me?.Sharing == true;
            _updatingFriendSharing = false;
        }
        FriendPlaySharing.IsEnabled = connected && !_friendsBusy;
        CreateFriendIdentityButton.IsEnabled = RestoreFriendIdentityButton.IsEnabled = _friendsOrigin is not null && !_friendsBusy;
        ShareFriendSkinButton.IsEnabled = connected && !_friendsBusy && AppPaths.SelectedAccountId is { Length: > 0 };
        ClearFriendSkinButton.IsEnabled = connected && !_friendsBusy;
        ClearFriendSkinButton.Visibility = VisibleWhen(!string.IsNullOrEmpty(me?.SkinHash));
    }

    private async void SaveFriendService_Click(object sender, RoutedEventArgs e) =>
        await FriendsOperationAsync(() => SwitchEndpointAsync(FriendsClient.ParseEndpoint(FriendServiceAddress.Text)));

    private async void UseBundledFriendService_Click(object sender, RoutedEventArgs e) =>
        await FriendsOperationAsync(() => SwitchEndpointAsync(BundledFriendsEndpoint()));

    private async void CreateFriendIdentity_Click(object sender, RoutedEventArgs e) =>
        await FriendsOperationAsync(async () =>
        {
            var origin = _friendsOrigin ?? throw new IOException("请先选择好友服务。");
            if (AppSecrets.Read(FriendSecretKey(origin)) is { } saved)
            {
                await OpenFriendsIdentityAsync(origin, saved, save: false);
                return;
            }
            var nickname = FriendNickname.Text.Trim();
            if (nickname.Length == 0) throw new IOException("请输入好友昵称。");
            var registered = await new FriendsClient(origin, null).CallAsync("register", HttpMethod.Post, new { name = nickname });
            var token = registered?["token"]?.GetValue<string>() ?? throw new IOException("好友服务未返回恢复密钥。");
            // Keep the credential even if the subsequent profile request fails.
            AppSecrets.Save(FriendSecretKey(origin), token);
            AppPaths.SetPreference("friendsEndpoint", origin.AbsoluteUri);
            await OpenFriendsIdentityAsync(origin, token, save: false);
        });

    private async void RestoreFriendIdentity_Click(object sender, RoutedEventArgs e) =>
        await FriendsOperationAsync(async () =>
        {
            var origin = _friendsOrigin ?? throw new IOException("请先选择好友服务。");
            var token = FriendRecovery.Password.Trim();
            FriendRecovery.Password = "";
            if (token.Length == 0) throw new IOException("请输入好友恢复密钥。");
            await OpenFriendsIdentityAsync(origin, token, save: true);
            AppPaths.SetPreference("friendsEndpoint", origin.AbsoluteUri);
        });

    private async void ExportFriendRecovery_Click(object sender, RoutedEventArgs e) =>
        await FriendsOperationAsync(async () =>
        {
            var origin = RequireFriends().Origin;
            var token = AppSecrets.Read(FriendSecretKey(origin)) ?? throw new IOException("本机没有可导出的恢复密钥。");
            var picker = new FileSavePicker { SuggestedFileName = "MC-Harbor-好友恢复密钥", SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeChoices.Add("文本文件", [".txt"]);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            if (await picker.PickSaveFileAsync() is not { } file) return;
            await FileIO.WriteTextAsync(file, token);
            ShowStatus("恢复密钥已导出，请妥善保管。", InfoBarSeverity.Success);
        });

    private async void FriendPlaySharing_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingFriendSharing || _friends is not { } friends) return;
        var sharing = FriendPlaySharing.IsOn;
        if (sharing == friends.Me.Sharing) return;
        await FriendsOperationAsync(async () =>
        {
            var client = RequireFriends();
            await client.CallAsync("me", HttpMethod.Put, new { sharing });
            await RefreshFriendsAsync();
            if (sharing) await UploadLocalPlayHistoryAsync(client);
        });
    }

    private async void ShareFriendSkin_Click(object sender, RoutedEventArgs e) =>
        await FriendsOperationAsync(async () =>
        {
            var client = RequireFriends();
            var profile = await ReadSkinProfileAsync();
            var path = profile["skinPath"]?.GetValue<string>() ?? throw new IOException("当前账号没有可用的皮肤。");
            var bytes = await File.ReadAllBytesAsync(path);
            LittleSkinClient.ValidateSkin(bytes);
            await client.CallAsync("me", HttpMethod.Put, new
            {
                skin = Convert.ToBase64String(bytes),
                skinModel = profile["model"]?.GetValue<string>() == "slim" ? "slim" : "default"
            });
            await RefreshFriendsAsync();
            ShowStatus("已共享当前账号皮肤。", InfoBarSeverity.Success);
        });

    private async void ClearFriendSkin_Click(object sender, RoutedEventArgs e) =>
        await FriendsOperationAsync(async () =>
        {
            await RequireFriends().CallAsync("me", HttpMethod.Put, new { clearSkin = true });
            await RefreshFriendsAsync();
            ShowStatus("已取消皮肤共享。", InfoBarSeverity.Success);
        });
}
