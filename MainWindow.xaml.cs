using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WinBao;

public partial class MainWindow : Window
{
    enum SortKey { Name, Size, Contents, Modified }

    readonly Settings settings = Settings.Load();
    readonly RowList rows = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly string? startPath;

    Node? root;
    string? rootPath;
    Node? chartCurrent;
    Scanner? scanner;
    CancellationTokenSource? cts;
    SortKey sortKey = SortKey.Size;
    bool sortDesc = true;
    bool syncing;
    bool scanning;

    public MainWindow(string? path)
    {
        InitializeComponent();
        startPath = path;
        Node.UseApparent = settings.UseApparent;
        if (settings.Width >= MinWidth && settings.Height >= MinHeight)
        {
            Width = Math.Min(settings.Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(settings.Height, SystemParameters.WorkArea.Height);
        }
        Tree.ItemsSource = rows;
        if (settings.Treemap) TreemapRadio.IsChecked = true;

        foreach (ChartBase chart in new ChartBase[] { Rings, Treemap })
        {
            chart.Activated += n => Reveal(n);
            chart.UpRequested += ChartUp;
            chart.ContextRequested += n => OpenMenu(BuildItemMenu(n, true));
        }

        timer.Tick += (_, _) => UpdateScanProgress();
        UpdateHeaders();
        ShowHome();
        Loaded += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(startPath)) StartScan(startPath);
        };
    }

    IntPtr Hwnd => new WindowInteropHelper(this).Handle;
    ChartBase ActiveChart => TreemapRadio.IsChecked == true ? Treemap : Rings;

    // ---------------------------------------------------------------- pages

    void ShowPage(UIElement page)
    {
        HomePage.Visibility = page == HomePage ? Visibility.Visible : Visibility.Collapsed;
        ResultPage.Visibility = page == ResultPage ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = page != HomePage;
        RescanButton.IsEnabled = page == ResultPage && !scanning;
    }

    void SetScanning(bool on)
    {
        scanning = on;
        ChartBase.Live = on;
        ScanBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ScanProgress.IsIndeterminate = on;
        RescanButton.IsEnabled = ResultPage.Visibility == Visibility.Visible && !on;
        if (on) timer.Start(); else timer.Stop();
    }

    void ShowHome()
    {
        cts?.Cancel();
        cts = null;
        SetScanning(false);
        root = null;
        rootPath = null;
        chartCurrent = null;
        rows.Clear();
        rows.RaiseReset();
        Rings.SetCurrent(null, null);
        Treemap.SetCurrent(null, null);
        ErrorBar.Visibility = Visibility.Collapsed;
        TitleText.Text = "Devices & Locations";
        Title = "Disk Usage Analyzer";
        LoadLocations();
        ShowPage(HomePage);
    }

    void LoadLocations()
    {
        var list = new List<Location>();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        list.Add(new Location { Name = "Home Folder", Path = home, Detail = home, Glyph = "\uE80F" });
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                string letter = d.Name.TrimEnd('\\');
                string label = d.VolumeLabel;
                if (string.IsNullOrWhiteSpace(label))
                    label = d.DriveType switch
                    {
                        DriveType.Removable => "Removable Disk",
                        DriveType.Network => "Network Drive",
                        DriveType.CDRom => "Optical Disc",
                        _ => "Local Disk",
                    };
                long total = d.TotalSize, free = d.AvailableFreeSpace;
                list.Add(new Location
                {
                    Name = $"{label} ({letter})",
                    Path = d.Name,
                    Detail = $"{d.DriveFormat}  ·  {Format.Size(total)} total",
                    Glyph = d.DriveType == DriveType.Removable ? "\uE88E" : d.DriveType == DriveType.Network ? "\uE8CE" : "\uEDA2",
                    HasUsage = total > 0,
                    Percent = total > 0 ? 100.0 * (total - free) / total : 0,
                    UsageText = $"{Format.Size(free)} available",
                });
            }
            catch { }
        }
        LocationList.ItemsSource = list;

        var recent = new List<Location>();
        foreach (string p in settings.Recent)
        {
            if (list.Any(l => string.Equals(l.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
            string name = Path.GetFileName(p.TrimEnd('\\'));
            recent.Add(new Location { Name = name.Length > 0 ? name : p, Path = p, Detail = p, Glyph = "\uE81C" });
        }
        RecentList.ItemsSource = recent;
        RecentHeader.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- scanning

    async void StartScan(string path)
    {
        try { path = Path.GetFullPath(path.Trim().Trim('"')); }
        catch { MessageBox.Show(this, "That is not a valid path.", "Disk Usage Analyzer"); return; }
        if (File.Exists(path)) path = Path.GetDirectoryName(path) ?? path;
        if (path.Length > 3) path = path.TrimEnd('\\');
        if (!Directory.Exists(path))
        {
            MessageBox.Show(this, $"\"{path}\" could not be found, or you do not have permission to open it.", "Disk Usage Analyzer",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            settings.Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            settings.Save();
            if (HomePage.Visibility == Visibility.Visible) LoadLocations();
            return;
        }

        cts?.Cancel();
        var myCts = cts = new CancellationTokenSource();
        var myScanner = scanner = new Scanner(path, settings.Excluded, myCts.Token);
        // The results page is shown straight away and fills in while the scan runs.
        root = myScanner.Root;
        rootPath = path;
        Tree.SelectedItem = null;
        ErrorBar.Visibility = Visibility.Collapsed;
        TitleText.Text = path;
        Title = $"{path} — Disk Usage Analyzer";
        ScanCounts.Text = "Scanning…";
        ScanPath.Text = path;
        SetScanning(true);
        RebuildRows(null);
        ShowPage(ResultPage);
        SelectRow(0);
        SetChart(root, null);
        Tree.Focus();

        Node? result = null;
        try
        {
            result = await Task.Factory.StartNew(myScanner.Scan, myCts.Token,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts == myCts)
                MessageBox.Show(this, ex.Message, "Scan failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        if (cts != myCts) return; // a newer scan or the home page took over
        SetScanning(false);
        if (result == null) { ShowHome(); return; }

        if (result.IsError && result.Children is { Length: 0 })
        {
            MessageBox.Show(this, $"\"{path}\" could not be read.", "Disk Usage Analyzer",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            ShowHome();
            return;
        }

        settings.AddRecent(path);
        RefreshLive();
        long errors = Interlocked.Read(ref myScanner.Errors);
        if (errors > 0)
        {
            ErrorText.Text = errors == 1
                ? "1 folder could not be read, so its contents are not counted."
                : $"{errors:N0} folders could not be read, so their contents are not counted.";
            ElevateButton.Visibility = Native.IsElevated() ? Visibility.Collapsed : Visibility.Visible;
            ErrorBar.Visibility = Visibility.Visible;
        }
    }

    void UpdateScanProgress()
    {
        Scanner? s = scanner;
        if (s == null || !scanning) return;
        ScanCounts.Text = $"Scanning…  {Interlocked.Read(ref s.Files):N0} files in {Interlocked.Read(ref s.Dirs):N0} folders  ·  " +
                          Format.Size(Interlocked.Read(ref s.Bytes));
        ScanPath.Text = s.Current;
        // Very long lists are not rebuilt on every tick; they catch up when the scan ends.
        if (rows.Count <= 30000) RefreshLive();
    }

    /// <summary>Brings the tree and the charts up to date with the (possibly still growing) data.</summary>
    void RefreshLive()
    {
        if (root == null) return;
        bool hadFocus = Tree.IsKeyboardFocusWithin;
        RebuildRows(ExpandedNodes());
        if (Tree.SelectedItem == null) SelectRow(0);
        Node current = chartCurrent != null && chartCurrent.IsDescendantOf(root) ? chartCurrent : root;
        chartCurrent = current;
        UpButton.IsEnabled = current != root;
        CurrentInfo.Text = $"{Format.Size(current.Size)}  ·  {Format.Items(current.Elements)}";
        Rings.Refresh();
        Treemap.Refresh();
        if (hadFocus) FocusSelectedRow();
    }

    // ---------------------------------------------------------------- tree rows

    Node[] Ordered(Node[] children)
    {
        if (scanning)
        {
            // Sizes are changing under us: sort on a snapshot of the keys so the sort stays consistent.
            var live = (Node[])children.Clone();
            if (sortKey == SortKey.Name)
                Array.Sort(live, (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            else
            {
                var keys = new long[live.Length];
                for (int i = 0; i < live.Length; i++)
                    keys[i] = sortKey switch
                    {
                        SortKey.Contents => live[i].Elements,
                        SortKey.Modified => live[i].MTime,
                        _ => live[i].Size,
                    };
                Array.Sort(keys, live);
            }
            if (sortDesc) Array.Reverse(live);
            return live;
        }
        if (sortKey == SortKey.Size && sortDesc) return children;
        var copy = (Node[])children.Clone();
        Comparison<Node> cmp = sortKey switch
        {
            SortKey.Name => (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
            SortKey.Contents => (a, b) => a.Elements.CompareTo(b.Elements),
            SortKey.Modified => (a, b) => a.MTime.CompareTo(b.MTime),
            _ => (a, b) => a.Size.CompareTo(b.Size),
        };
        Array.Sort(copy, sortDesc ? (a, b) => cmp(b, a) : cmp);
        return copy;
    }

    void Append(List<Row> target, Node parent, int depth, HashSet<Node>? expanded)
    {
        if (parent.Children == null) return;
        foreach (Node c in Ordered(parent.Children))
        {
            var row = new Row(c, depth);
            target.Add(row);
            if (expanded != null && row.CanExpand && expanded.Contains(c))
            {
                row.Expanded = true;
                Append(target, c, depth + 1, expanded);
            }
        }
    }

    /// <summary>Rebuilds every row, keeping the given folders expanded and the selection where it was.</summary>
    void RebuildRows(HashSet<Node>? expanded)
    {
        Node? selected = (Tree.SelectedItem as Row)?.Node;
        rows.Clear();
        if (root != null)
        {
            bool open = expanded == null || expanded.Contains(root);
            rows.Add(new Row(root, 0) { Expanded = open });
            if (open) Append(rows, root, 1, expanded);
        }
        NotifyRows(selected);
    }

    HashSet<Node> ExpandedNodes()
    {
        var set = new HashSet<Node>();
        foreach (Row r in rows)
            if (r.Expanded) set.Add(r.Node);
        return set;
    }

    void NotifyRows(Node? keepSelected)
    {
        syncing = true;
        try
        {
            rows.RaiseReset();
            if (keepSelected != null)
            {
                int i = rows.FindIndex(r => r.Node == keepSelected);
                if (i >= 0) Tree.SelectedIndex = i;
            }
        }
        finally { syncing = false; }
    }

    void Expand(int index)
    {
        Row row = rows[index];
        if (row.Expanded || !row.CanExpand) return;
        var add = new List<Row>();
        Append(add, row.Node, row.Depth + 1, null);
        rows.InsertRange(index + 1, add);
        row.Expanded = true;
        NotifyRows((Tree.SelectedItem as Row)?.Node);
    }

    void Collapse(int index)
    {
        Row row = rows[index];
        if (!row.Expanded) return;
        int n = 0;
        while (index + 1 + n < rows.Count && rows[index + 1 + n].Depth > row.Depth) n++;
        Node? selected = (Tree.SelectedItem as Row)?.Node;
        bool selectionInside = selected != null && selected != row.Node && selected.IsDescendantOf(row.Node);
        rows.RemoveRange(index + 1, n);
        row.Expanded = false;
        NotifyRows(selectionInside ? null : selected);
        if (selectionInside) SelectRow(index);
    }

    void Toggle(Row row)
    {
        int i = rows.IndexOf(row);
        if (i < 0) return;
        if (row.Expanded) Collapse(i); else Expand(i);
    }

    void SelectRow(int index)
    {
        if (index < 0 || index >= rows.Count) return;
        Tree.SelectedIndex = index;
        Tree.ScrollIntoView(rows[index]);
    }

    /// <summary>Expands whatever is needed to show the node in the tree, then selects it.</summary>
    void Reveal(Node node)
    {
        if (root == null || rows.Count == 0 || !node.IsDescendantOf(root)) return;
        var chain = new List<Node>();
        for (Node? n = node; n != null && n != root; n = n.Parent) chain.Add(n);
        chain.Reverse();
        int idx = 0;
        foreach (Node next in chain)
        {
            Expand(idx);
            int depth = rows[idx].Depth;
            int j = idx + 1;
            while (j < rows.Count && rows[j].Depth > depth && rows[j].Node != next) j++;
            if (j >= rows.Count || rows[j].Node != next) break;
            idx = j;
        }
        if (Tree.SelectedIndex == idx) ApplySelection(rows[idx].Node);
        else SelectRow(idx);
    }

    void OnTreeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing) return;
        if (Tree.SelectedItem is Row row) ApplySelection(row.Node);
    }

    void ApplySelection(Node node)
    {
        if (node.IsDir) SetChart(node, null);
        else SetChart(node.Parent ?? node, node);
    }

    void OnChevronClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Row row && row.CanExpand)
        {
            Toggle(row);
            e.Handled = true;
        }
    }

    void OnTreeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.OriginalSource is FrameworkElement fe && fe.DataContext is Row row)
        {
            if (fe.Tag as string == "chev") return;
            if (row.CanExpand) Toggle(row);
            else if (!row.Node.IsDir) OpenInExplorer(row.Node);
        }
    }

    void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (Tree.SelectedItem is not Row row || Keyboard.Modifiers != ModifierKeys.None) return;
        int i = Tree.SelectedIndex;
        switch (e.Key)
        {
            case Key.Right:
            case Key.Add:
                if (row.CanExpand && !row.Expanded) Expand(i);
                else if (row.Expanded && i + 1 < rows.Count) SelectRow(i + 1);
                e.Handled = true;
                break;
            case Key.Left:
            case Key.Subtract:
                if (row.Expanded) Collapse(i);
                else if (row.Node.Parent != null)
                {
                    int p = rows.FindIndex(r => r.Node == row.Node.Parent);
                    if (p >= 0) SelectRow(p);
                }
                e.Handled = true;
                break;
            case Key.Enter:
                if (row.CanExpand) Toggle(row);
                e.Handled = true;
                break;
        }
        if (e.Handled) FocusSelectedRow();
    }

    void FocusSelectedRow()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Tree.SelectedItem != null &&
                Tree.ItemContainerGenerator.ContainerFromItem(Tree.SelectedItem) is ListBoxItem item)
                item.Focus();
        });
    }

    void OnTreeRightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && fe.DataContext is Row row)
        {
            Tree.SelectedItem = row;
            OpenMenu(BuildItemMenu(row.Node, false));
            e.Handled = true;
        }
    }

    void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        var key = Enum.Parse<SortKey>((string)((Button)sender).Tag);
        if (key == sortKey) sortDesc = !sortDesc;
        else
        {
            sortKey = key;
            sortDesc = key != SortKey.Name;
        }
        UpdateHeaders();
        RebuildRows(ExpandedNodes());
    }

    void UpdateHeaders()
    {
        string arrow = sortDesc ? "  ▾" : "  ▴";
        HdrName.Content = "Folder" + (sortKey == SortKey.Name ? arrow : "");
        HdrSize.Content = "Size" + (sortKey == SortKey.Size ? arrow : "");
        HdrContents.Content = "Contents" + (sortKey == SortKey.Contents ? arrow : "");
        HdrModified.Content = "Modified" + (sortKey == SortKey.Modified ? arrow : "");
    }

    // ---------------------------------------------------------------- charts

    void SetChart(Node current, Node? selected)
    {
        chartCurrent = current;
        Rings.SetCurrent(current, selected);
        Treemap.SetCurrent(current, selected);
        UpButton.IsEnabled = current != root;
        CurrentName.Text = current == root ? current.Name : current.Name;
        CurrentName.ToolTip = current.FullPath;
        CurrentInfo.Text = $"{Format.Size(current.Size)}  ·  {Format.Items(current.Elements)}";
    }

    void ChartUp()
    {
        if (chartCurrent?.Parent != null && chartCurrent != root) Reveal(chartCurrent.Parent);
    }

    void OnChartUp(object sender, RoutedEventArgs e) => ChartUp();

    void OnChartKindChanged(object sender, RoutedEventArgs e)
    {
        if (Rings == null || Treemap == null) return;
        bool treemap = TreemapRadio.IsChecked == true;
        Treemap.Visibility = treemap ? Visibility.Visible : Visibility.Collapsed;
        Rings.Visibility = treemap ? Visibility.Collapsed : Visibility.Visible;
        settings.Treemap = treemap;
    }

    // ---------------------------------------------------------------- item actions

    static void OpenMenu(ContextMenu menu)
    {
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    static MenuItem Item(string header, Action action, string? gesture = null, bool enabled = true)
    {
        var mi = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
        mi.Click += (_, _) => action();
        return mi;
    }

    ContextMenu BuildItemMenu(Node node, bool chart)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item(node.IsDir ? "Open Folder" : "Show in Folder", () => OpenInExplorer(node), "Ctrl+Enter"));
        menu.Items.Add(Item("Copy Path to Clipboard", () => CopyPath(node), "Ctrl+C"));
        menu.Items.Add(Item("Properties", () => Native.ShowProperties(node.FullPath, Hwnd)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Move to Recycle Bin", () => Trash(node), "Delete", node != root && !scanning));
        if (chart)
        {
            ChartBase c = ActiveChart;
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Go to Parent Folder", ChartUp, "Alt+Up", chartCurrent != root));
            menu.Items.Add(Item("Zoom In", () => c.Zoom(-1), "Ctrl++"));
            menu.Items.Add(Item("Zoom Out", () => c.Zoom(1), "Ctrl+-"));
        }
        else if (node.IsDir && node != root)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Scan This Folder", () => StartScan(node.FullPath)));
        }
        return menu;
    }

    void OpenInExplorer(Node node)
    {
        try
        {
            string path = node.FullPath;
            if (node.IsDir) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false });
            else Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Disk Usage Analyzer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void CopyPath(Node node)
    {
        try { Clipboard.SetText(node.FullPath); } catch { }
    }

    void Trash(Node node)
    {
        if (root == null || node == root || node.Parent == null || scanning) return;
        string path = node.FullPath;
        string what = node.IsDir
            ? $"the folder \"{node.Name}\" and everything in it ({Format.Size(node.Size)})"
            : $"\"{node.Name}\" ({Format.Size(node.Size)})";
        if (MessageBox.Show(this, $"Move {what} to the Recycle Bin?\n\n{path}", "Move to Recycle Bin",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;

        bool gone;
        Mouse.OverrideCursor = Cursors.Wait;
        try { gone = Native.MoveToRecycleBin(path, Hwnd); }
        finally { Mouse.OverrideCursor = null; }
        if (!gone)
        {
            MessageBox.Show(this, $"\"{node.Name}\" could not be moved to the Recycle Bin.", "Disk Usage Analyzer",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Node parent = node.Parent;
        HashSet<Node> expanded = ExpandedNodes();
        node.RemoveFromParent();
        Tree.SelectedItem = null;
        RebuildRows(expanded);
        Node show = chartCurrent != null && chartCurrent.IsDescendantOf(root) ? chartCurrent : parent;
        Reveal(Tree.SelectedItem is Row ? show : parent);
        SetChart(show, null);
    }

    // ---------------------------------------------------------------- commands

    void OnScanFolder(object sender, RoutedEventArgs e) => ScanFolder();

    void ScanFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Select a Folder to Scan" };
        if (rootPath != null) dlg.InitialDirectory = rootPath;
        if (dlg.ShowDialog(this) == true) StartScan(dlg.FolderName);
    }

    void OnRescan(object sender, RoutedEventArgs e) => Rescan();

    void Rescan()
    {
        if (rootPath != null && ResultPage.Visibility == Visibility.Visible && !scanning) StartScan(rootPath);
    }

    void OnBack(object sender, RoutedEventArgs e) => ShowHome();
    void OnCancelScan(object sender, RoutedEventArgs e) => ShowHome();
    void OnDismissError(object sender, RoutedEventArgs e) => ErrorBar.Visibility = Visibility.Collapsed;

    void OnLocationClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Location loc) StartScan(loc.Path);
    }

    void OnMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Scan Folder…", ScanFolder, "Ctrl+O"));
        menu.Items.Add(Item("Rescan", Rescan, "F5", RescanButton.IsEnabled));
        menu.Items.Add(new Separator());
        var apparent = new MenuItem
        {
            Header = "Show Apparent Sizes",
            IsCheckable = true,
            IsChecked = Node.UseApparent,
            IsEnabled = !scanning,
            ToolTip = "Show the length of files instead of the space they take up on disk",
        };
        apparent.Click += (_, _) => SetApparent(apparent.IsChecked);
        menu.Items.Add(apparent);
        menu.Items.Add(Item("Preferences…", () => new PreferencesWindow(this, settings).ShowDialog()));
        menu.Items.Add(Item("Clear Recent Folders", () =>
        {
            settings.Recent.Clear();
            settings.Save();
            if (HomePage.Visibility == Visibility.Visible) LoadLocations();
        }, null, settings.Recent.Count > 0));
        if (!Native.IsElevated())
            menu.Items.Add(Item("Restart as Administrator", RestartElevated));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Keyboard Shortcuts", () => InfoWindow.ShowShortcuts(this), "F1"));
        menu.Items.Add(Item("About Disk Usage Analyzer", () => InfoWindow.ShowAbout(this)));
        menu.PlacementTarget = MenuButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    void SetApparent(bool value)
    {
        if (scanning) return;
        Node.UseApparent = value;
        settings.UseApparent = value;
        settings.Save();
        if (root == null) return;
        root.SortRecursive();
        RebuildRows(ExpandedNodes());
        if (chartCurrent != null) SetChart(chartCurrent, ActiveChart.Selected);
    }

    void OnRestartElevated(object sender, RoutedEventArgs e) => RestartElevated();

    void RestartElevated()
    {
        try
        {
            string exe = Environment.ProcessPath!;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            if (rootPath != null) psi.Arguments = $"\"{rootPath.TrimEnd('\\')}\\.\"";
            Process.Start(psi);
            Application.Current.Shutdown();
        }
        catch { /* the user declined the elevation prompt */ }
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HandleKey(key, Keyboard.Modifiers)) e.Handled = true;
    }

    /// <summary>Window-level keyboard shortcuts. Returns true if the key was used.</summary>
    bool HandleKey(Key key, ModifierKeys mod)
    {
        bool results = ResultPage.Visibility == Visibility.Visible;
        Node? selected = (Tree.SelectedItem as Row)?.Node;
        bool handled = true;

        if (mod == ModifierKeys.Control && key == Key.O) ScanFolder();
        else if ((mod == ModifierKeys.None && key == Key.F5) || (mod == ModifierKeys.Control && key == Key.R)) Rescan();
        else if (mod == ModifierKeys.Alt && key == Key.Left && BackButton.IsEnabled) ShowHome();
        else if (mod == ModifierKeys.None && key == Key.Escape && scanning) ShowHome();
        else if (mod == ModifierKeys.None && key == Key.F1) InfoWindow.ShowShortcuts(this);
        else if (results && mod == ModifierKeys.Alt && key == Key.Up) ChartUp();
        else if (results && mod == ModifierKeys.Control && (key == Key.OemPlus || key == Key.Add)) ActiveChart.Zoom(-1);
        else if (results && mod == ModifierKeys.Control && (key == Key.OemMinus || key == Key.Subtract)) ActiveChart.Zoom(1);
        else if (results && selected != null && mod == ModifierKeys.Control && key == Key.C) CopyPath(selected);
        else if (results && selected != null && mod == ModifierKeys.Control && key == Key.Enter) OpenInExplorer(selected);
        else if (results && selected != null && mod == ModifierKeys.None && key == Key.Delete) Trash(selected);
        else handled = false;
        return handled;
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            e.Effects = DragDropEffects.Copy;
            HandleDroppedFiles(files);
        }
        e.Handled = true;
    }

    /// <summary>Scans the first dropped item (a dropped file scans the folder it is in).</summary>
    void HandleDroppedFiles(string[] files)
    {
        if (files.Length == 0) return;
        string path = files[0];
        Dispatcher.BeginInvoke(() => StartScan(path));
    }

    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        cts?.Cancel();
        if (WindowState == WindowState.Normal)
        {
            settings.Width = ActualWidth;
            settings.Height = ActualHeight;
        }
        settings.Save();
    }
}
