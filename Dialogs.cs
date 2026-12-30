using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WinBao;

/// <summary>Preferences: the list of folders that scans should skip.</summary>
public sealed class PreferencesWindow : Window
{
    readonly Settings settings;
    readonly ListBox list = new() { MinHeight = 180 };

    public PreferencesWindow(Window owner, Settings s)
    {
        settings = s;
        Owner = owner;
        Title = "Preferences";
        Width = 520;
        Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResize;

        var root = new DockPanel { Margin = new Thickness(16) };
        var head = new StackPanel();
        head.Children.Add(new TextBlock { Text = "Locations to Ignore", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        head.Children.Add(new TextBlock
        {
            Text = "These folders are skipped whenever a scan runs.",
            Opacity = 0.65,
            Margin = new Thickness(0, 2, 0, 10),
        });
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var add = new Button { Content = "Add…", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        var remove = new Button { Content = "Remove", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Close", Padding = new Thickness(14, 5, 14, 5), IsCancel = true, IsDefault = true };
        add.Click += (_, _) => Add();
        remove.Click += (_, _) =>
        {
            if (list.SelectedItem is string p)
            {
                settings.Excluded.Remove(p);
                settings.Save();
                Reload();
            }
        };
        close.Click += (_, _) => Close();
        buttons.Children.Add(add);
        buttons.Children.Add(remove);
        var bottom = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        bottom.Children.Add(close);
        bottom.Children.Add(buttons);
        close.Margin = new Thickness(0, 10, 0, 0);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(list);
        Content = root;
        Reload();
    }

    void Reload()
    {
        list.ItemsSource = null;
        list.ItemsSource = settings.Excluded.ToList();
    }

    void Add()
    {
        var dlg = new OpenFolderDialog { Title = "Choose a folder to ignore" };
        if (dlg.ShowDialog(this) != true) return;
        string p = dlg.FolderName;
        if (!settings.Excluded.Contains(p, StringComparer.OrdinalIgnoreCase))
        {
            settings.Excluded.Add(p);
            settings.Save();
            Reload();
        }
    }
}

/// <summary>A small read-only text window used for About and Keyboard Shortcuts.</summary>
public sealed class InfoWindow : Window
{
    public InfoWindow(Window owner, string title, string heading, IEnumerable<(string left, string right)> lines, string? footer = null)
    {
        Owner = owner;
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;

        var root = new StackPanel { Margin = new Thickness(24, 18, 24, 18), MinWidth = 340 };
        root.Children.Add(new TextBlock { Text = heading, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int r = 0;
        foreach ((string left, string right) in lines)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = left, Margin = new Thickness(0, 3, 24, 3), Opacity = right.Length > 0 ? 1 : 0.8, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
            Grid.SetRow(l, r);
            if (right.Length == 0) Grid.SetColumnSpan(l, 2);
            grid.Children.Add(l);
            if (right.Length > 0)
            {
                var t = new TextBlock { Text = right, Margin = new Thickness(0, 3, 0, 3), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
                Grid.SetRow(t, r);
                Grid.SetColumn(t, 1);
                grid.Children.Add(t);
            }
            r++;
        }
        root.Children.Add(grid);
        if (footer != null)
            root.Children.Add(new TextBlock { Text = footer, Opacity = 0.6, FontSize = 12, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
        var ok = new Button { Content = "Close", IsDefault = true, IsCancel = true, Padding = new Thickness(22, 5, 22, 5), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        ok.Click += (_, _) => Close();
        root.Children.Add(ok);
        Content = root;
    }

    public static void ShowAbout(Window owner)
    {
        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0";
        new InfoWindow(owner, "About", "Disk Usage Analyzer", new[]
        {
            ($"Version {version}", ""),
            ("A graphical tool to see where your disk space has gone, for Windows 10 and later.", ""),
            ("Scan a drive or folder, browse the tree sorted by size, and explore it as a rings chart or a treemap.", ""),
        }, "Junctions and symbolic links are not followed. Files with several hard links are counted once on NTFS.").ShowDialog();
    }

    public static void ShowShortcuts(Window owner)
    {
        new InfoWindow(owner, "Keyboard Shortcuts", "Keyboard Shortcuts", new[]
        {
            ("Scan a folder", "Ctrl+O"),
            ("Rescan the current location", "F5 or Ctrl+R"),
            ("Back to devices and locations", "Alt+Left"),
            ("Expand / collapse a folder", "Right / Left"),
            ("Show the parent folder in the chart", "Alt+Up"),
            ("Show more / fewer chart levels", "Ctrl+Plus / Ctrl+Minus"),
            ("Open the selected folder", "Ctrl+Enter"),
            ("Copy the selected path", "Ctrl+C"),
            ("Move the selected item to the Recycle Bin", "Delete"),
            ("Show this list", "F1"),
        }).ShowDialog();
    }
}
