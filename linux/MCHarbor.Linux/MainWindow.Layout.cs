using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using ShapePath = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using MCHarbor.Core.Services;
using MCHarbor.Linux.Controls;

namespace MCHarbor.Linux;

public sealed partial class MainWindow
{
    private static Grid Between(Control leading, params Control[] trailing)
    {
        var grid = new Grid { ColumnDefinitions = new("*,Auto") };
        leading.VerticalAlignment = VerticalAlignment.Center; grid.Children.Add(leading);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in trailing) actions.Children.Add(child);
        Grid.SetColumn(actions, 1); grid.Children.Add(actions); return grid;
    }
    private static Control PageScroll(Control content, double inset = 28)
    {
        content.Margin = new Thickness(inset, 14, inset, 28); return Scroll(content);
    }
    private static StackPanel Spaced(double spacing, params Control[] children)
    { var stack = VStack(children); stack.Spacing = spacing; return stack; }
    private static Control EmptyState(string title, string detail = "", string icon = "游戏")
    {
        var mark = HarborIcon(icon, 36); mark.Opacity = .48;
        var stack = Spaced(12, mark, Label(title, 20), Secondary(detail));
        foreach (var child in stack.Children) child.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Margin = new Thickness(20, 48); return stack;
    }
    private static Control HarborIcon(string name, double size = 20)
    {
        var data = name switch
        {
            "游戏" => "M3 3H17V17H3Z M6 6H14V11H6Z M6 14H9 M12 14H14",
            "下载" => "M10 2V13 M5 9L10 14L15 9 M3 14V18H17V14",
            "模组夹" => "M2 5H8L10 7H18V17H2Z M2 5V3H8L10 5H18V7",
            "账号" => "M13.5 6A3.5 3.5 0 1 1 6.5 6A3.5 3.5 0 1 1 13.5 6 M3 18C3 11 17 11 17 18",
            "联机" => "M7 6A3 3 0 1 1 1 6A3 3 0 1 1 7 6 M19 6A3 3 0 1 1 13 6A3 3 0 1 1 19 6 M13 16A3 3 0 1 1 7 16A3 3 0 1 1 13 16 M7 6H13 M5 9L8 13 M15 9L12 13",
            "好友" => "M10 6A3 3 0 1 1 4 6A3 3 0 1 1 10 6 M2 18V16C2 11 12 11 12 16V18 M13 3C18 3 18 9 13 9 M14 12C18 12 19 14 19 18",
            "设置" => "M3 5H17 M3 10H17 M3 15H17 M7 2V8 M13 7V13 M7 12V18",
            "搜索" => "M13 8A5 5 0 1 1 3 8A5 5 0 1 1 13 8 M12 12L18 18",
            "更多" => "M4 10A1 1 0 1 1 2 10A1 1 0 1 1 4 10 M11 10A1 1 0 1 1 9 10A1 1 0 1 1 11 10 M18 10A1 1 0 1 1 16 10A1 1 0 1 1 18 10",
            "刷新" => "M17 8A7 7 0 1 0 17 13 M13 8H18V3",
            _ => "M4 10H16 M10 4V16"
        };
        var path = new ShapePath { Data = Geometry.Parse(data), Width = 20, Height = 20, Stretch = Stretch.None, StrokeThickness = 1.35 };
        path.Bind(Shape.StrokeProperty, path.GetResourceObservable("HarborIcons"));
        var canvas = new Canvas { Width = 20, Height = 20 }; canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, Child = canvas };
    }
    private static Control SearchField(TextBox input)
    {
        var grid = new Grid { ColumnDefinitions = new("*,26") }; grid.Children.Add(input);
        var icon = HarborIcon("搜索", 16); icon.VerticalAlignment = VerticalAlignment.Center; icon.IsHitTestVisible = false;
        Grid.SetColumn(icon, 1); grid.Children.Add(icon); return grid;
    }
    private static Control Segments(string[] titles, Action<int> selected, int initial = 0)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        for (var i = 0; i < titles.Length; i++)
        {
            var index = i; var button = new Button { Content = titles[i], Tag = "segment:" + titles[i] }; button.Classes.Add("segment");
            button.Classes.Set("selected", i == initial);
            button.Click += (_, _) => { foreach (var item in panel.Children.OfType<Button>()) item.Classes.Set("selected", ReferenceEquals(item, button)); selected(index); };
            panel.Children.Add(button);
        }
        return panel;
    }
    private static void SelectSegment(Control segments, int index)
    {
        if (segments is StackPanel panel && panel.Children.ElementAtOrDefault(index) is Button button)
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    }
    private Button More(params Button[] actions)
    {
        var button = new Button { Content = HarborIcon("更多", 18), Width = 36, Height = 36, Padding = new Thickness(0), Tag = "more-menu" };
        Avalonia.Automation.AutomationProperties.SetName(button, "更多操作");
        ToolTip.SetTip(button, "更多操作");
        var menu = new MenuFlyout();
        foreach (var action in actions)
        {
            var item = new MenuItem { Header = action.Content };
            item.Click += (_, _) => action.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            menu.Items.Add(item);
        }
        button.Flyout = menu; return button;
    }
    private void UpdateAccountBadge()
    {
        var account = _model.SelectedAccount;
        var text = Spaced(3, Label(account?.Name ?? HarborHost.GetPreference("username", "Player"), 12), Secondary(account?.KindLabel ?? "未选择游戏账号"));
        ((TextBlock)text.Children[1]).FontSize = 10;
        Control portrait = account is null ? HarborIcon("账号", 26) : new SkinHead(_accountPortraitPaths.GetValueOrDefault(account.Id)) { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        var row = new Grid { ColumnDefinitions = new("39,*") }; row.Children.Add(portrait); Grid.SetColumn(text, 1); row.Children.Add(text);
        var badge = this.FindControl<Button>("AccountBadge")!; badge.Content = row;
    }
}
