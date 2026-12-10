using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using NetBlock.Models;
using NetBlock.Services;
using WinForms = System.Windows.Forms;

namespace NetBlock
{
    /// <summary>
    /// 主窗口：扫描 → 列表确认 → 阻止 / 一键恢复。
    /// 所有防火墙与扫描操作都在 Task.Run 后台线程执行，UI 只接收纯数据。
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly ObservableCollection<ExeItem> _items = new ObservableCollection<ExeItem>();
        private readonly Queue<string> _logLines = new Queue<string>();
        private List<FirewallRuleInfo> _groupRules = new List<FirewallRuleInfo>();
        private CancellationTokenSource _cts;
        private bool _busy;
        private bool _closingConfirmed;
        private bool _suppressCountUpdate;

        public MainWindow()
        {
            InitializeComponent();
            ItemsGrid.ItemsSource = _items;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Log("NetBlock 已启动。流程：选择文件夹 → 扫描 → 勾选确认 → [阻止选中联网]；[一键恢复全部] 可撤回所有阻止。");
            Log("说明：仅阻止所选 exe 自身的联网（不含其启动的文件夹外进程）；规则对新连接生效，已建立的连接可能不会立即断开，必要时重启目标程序。");
            Log("安全保证：只创建/删除分组为 NetBlock 的规则，不修改防火墙策略与任何现有规则；系统目录、本程序自身、网络路径、超长路径自动跳过。");
            await RefreshStatusAsync();
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            NativeMethods.AllowDragDrop(new WindowInteropHelper(this).Handle);
        }

        #region 状态刷新

        private async Task RefreshStatusAsync()
        {
            try
            {
                var data = await Task.Run(() =>
                {
                    var state = FirewallService.GetState();
                    var rules = state.ServiceReachable
                        ? FirewallService.GetGroupRules()
                        : new List<FirewallRuleInfo>();
                    return Tuple.Create(state, rules);
                });
                FirewallState fwState = data.Item1;
                _groupRules = data.Item2;

                var blockedPaths = new HashSet<string>(
                    _groupRules.Select(r => r.ApplicationName).Where(p => !string.IsNullOrEmpty(p)),
                    StringComparer.OrdinalIgnoreCase);
                StatusText.Text = string.Format("当前已阻止 {0} 个程序（{1} 条 NetBlock 规则）",
                    blockedPaths.Count, _groupRules.Count);
                WarningText.Text = fwState.Warning ?? "";
                WarningText.Visibility = string.IsNullOrEmpty(fwState.Warning)
                    ? Visibility.Collapsed : Visibility.Visible;

                foreach (var item in _items)
                {
                    if (!item.IsSelectable) continue;
                    int count = _groupRules.Count(r =>
                        string.Equals(r.ApplicationName, item.FullPath, StringComparison.OrdinalIgnoreCase));
                    item.BlockedRuleCount = count;
                    item.Status = count >= 2 ? ExeStatus.Blocked
                        : count == 1 ? ExeStatus.PartialBlocked
                        : ExeStatus.NotBlocked;
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "无法读取防火墙状态";
                WarningText.Text = ex.Message;
                WarningText.Visibility = Visibility.Visible;
                Log("刷新防火墙状态失败：" + ex.Message);
            }
        }

        private void UpdateSelectedCount()
        {
            SelectedCountText.Text = string.Format("已勾选 {0} 个", _items.Count(i => i.IsSelected));
        }

        private void Item_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!_suppressCountUpdate && e.PropertyName == nameof(ExeItem.IsSelected))
                UpdateSelectedCount();
        }

        #endregion

        #region 文件夹选择与扫描

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            using (var dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "选择要扫描的文件夹";
                dlg.ShowNewFolderButton = false;
                if (Directory.Exists(FolderPathBox.Text)) dlg.SelectedPath = FolderPathBox.Text;
                if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                    FolderPathBox.Text = dlg.SelectedPath;
            }
        }

        private void FolderPathBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !_busy) Scan_Click(sender, e);
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Any(Directory.Exists))
                    e.Effects = DragDropEffects.Copy;
            }
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            string dir = paths?.FirstOrDefault(Directory.Exists);
            if (dir == null) return;
            FolderPathBox.Text = dir;
            Log("已通过拖拽设置文件夹：" + dir);
        }

        private async void Scan_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string root = PathGuard.Normalize(FolderPathBox.Text);
            if (root == null || !Directory.Exists(root))
            {
                MessageBox.Show(this, "文件夹不存在或路径无效，请重新输入。", "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool recursive = RecursiveCheck.IsChecked == true;
            SetBusy(true);
            _cts = new CancellationTokenSource();
            var progress = new Progress<ScanProgress>(p =>
                ProgressText.Text = string.Format("已发现 {0} 个 exe… {1}", p.Found, p.CurrentDir));
            Log("开始扫描：" + root + (recursive ? "（含子文件夹）" : "（仅当前文件夹）"));
            try
            {
                ScanResult scan = await Task.Run(() =>
                    FolderScanner.Scan(root, recursive, progress, _cts.Token));
                BuildList(scan);
                Log(string.Format("扫描完成：找到 {0} 个 exe，其中可选 {1} 个。",
                    scan.ExePaths.Count, _items.Count(i => i.IsSelectable)));
                foreach (string skipped in scan.SkippedDirs.Distinct().Take(10))
                    Log("  跳过目录：" + skipped);
                if (scan.SkippedDirs.Count > 10)
                    Log(string.Format("  …另有 {0} 个目录被跳过", scan.SkippedDirs.Count - 10));
                await RefreshStatusAsync();
                if (_items.Count == 0)
                    MessageBox.Show(this, "该文件夹下没有找到 exe 文件。", "NetBlock",
                        MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (OperationCanceledException)
            {
                Log("扫描已取消。");
            }
            catch (Exception ex)
            {
                Log("扫描失败：" + ex.Message);
                MessageBox.Show(this, "扫描失败：\n" + ex.Message, "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                ProgressText.Text = "";
                _cts.Dispose();
                _cts = null;
                SetBusy(false);
            }
        }

        private void BuildList(ScanResult scan)
        {
            _suppressCountUpdate = true;
            _items.Clear();
            foreach (string raw in scan.ExePaths)
            {
                string path = PathGuard.Normalize(raw) ?? raw;
                var item = new ExeItem
                {
                    FullPath = path,
                    FileName = Path.GetFileName(path),
                    SkipReason = PathGuard.GetSkipReason(path)
                };
                item.IsSelected = item.IsSelectable;
                item.PropertyChanged += Item_PropertyChanged;
                _items.Add(item);
            }
            _suppressCountUpdate = false;
            UpdateSelectedCount();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
            Log("正在取消…");
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            _suppressCountUpdate = true;
            foreach (var item in _items)
                if (item.IsSelectable) item.IsSelected = true;
            _suppressCountUpdate = false;
            UpdateSelectedCount();
        }

        private void SelectNone_Click(object sender, RoutedEventArgs e)
        {
            _suppressCountUpdate = true;
            foreach (var item in _items) item.IsSelected = false;
            _suppressCountUpdate = false;
            UpdateSelectedCount();
        }

        #endregion

        #region 阻止与恢复

        private async void Block_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var targets = _items.Where(i => i.IsSelectable && i.IsSelected)
                                .Select(i => i.FullPath).ToList();
            if (targets.Count == 0)
            {
                MessageBox.Show(this, "请先勾选要阻止联网的 exe。", "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string msg = string.Format(
                "即将阻止 {0} 个程序联网（入站 + 出站），最多创建 {1} 条防火墙规则。\n\n" +
                "· 已阻止的程序会自动跳过，不会重复创建\n" +
                "· 不修改任何现有规则与防火墙设置\n" +
                "· 规则对新连接生效，已建立的连接可能不会立即断开\n\n确定执行吗？",
                targets.Count, targets.Count * 2);
            if (MessageBox.Show(this, msg, "确认阻止", MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK) return;

            SetBusy(true);
            _cts = new CancellationTokenSource();
            var progress = new Progress<OpProgress>(p =>
                ProgressText.Text = string.Format("正在阻止 {0}/{1}：{2}", p.Done, p.Total, p.Current));
            try
            {
                BlockResult result = await Task.Run(() =>
                    FirewallService.BlockPaths(targets, progress, _cts.Token));
                Log(string.Format("阻止完成：新增 {0} 条规则，{1} 个程序原本已阻止（跳过），失败 {2} 项。",
                    result.AddedRules, result.SkippedExes, result.Failed.Count));
                foreach (Failure f in result.Failed)
                    Log("  失败：" + f.Target + " — " + f.Message);
                await RefreshStatusAsync();
            }
            catch (OperationCanceledException)
            {
                Log("阻止操作已取消（已创建的规则可用一键恢复清除）。");
                await RefreshStatusAsync();
            }
            catch (Exception ex)
            {
                Log("阻止失败：" + ex.Message);
                MessageBox.Show(this, "阻止失败：\n" + ex.Message, "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                ProgressText.Text = "";
                _cts.Dispose();
                _cts = null;
                SetBusy(false);
            }
        }

        private async void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            List<FirewallRuleInfo> rules;
            try
            {
                rules = await Task.Run(() => FirewallService.GetGroupRules());
            }
            catch (Exception ex)
            {
                SetBusy(false);
                MessageBox.Show(this, "读取防火墙规则失败：\n" + ex.Message, "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            SetBusy(false);

            if (rules.Count == 0)
            {
                MessageBox.Show(this, "当前没有 NetBlock 创建的阻止规则，无需恢复。", "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            int programs = rules.Select(r => r.ApplicationName)
                .Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();
            string msg = string.Format(
                "即将删除 NetBlock 创建的全部 {0} 条防火墙规则（涉及 {1} 个程序），恢复其联网。\n\n" +
                "只会删除分组为 NetBlock 的规则，不会触碰其它任何规则。\n\n确定执行吗？",
                rules.Count, programs);
            if (MessageBox.Show(this, msg, "确认恢复", MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK) return;

            SetBusy(true);
            var progress = new Progress<OpProgress>(p =>
                ProgressText.Text = string.Format("正在恢复 {0}/{1}…", p.Done, p.Total));
            try
            {
                RestoreResult result = await Task.Run(() => FirewallService.RestoreGroup(progress));
                Log(string.Format("一键恢复完成：删除 {0} 条规则，失败 {1} 项。",
                    result.Removed, result.Failed.Count));
                foreach (Failure f in result.Failed)
                    Log("  失败：" + f.Target + " — " + f.Message);
                if (result.Failed.Count == 0)
                    Log("所有被阻止程序已恢复联网。");
                await RefreshStatusAsync();
            }
            catch (Exception ex)
            {
                Log("恢复失败：" + ex.Message);
                MessageBox.Show(this, "恢复失败：\n" + ex.Message, "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                ProgressText.Text = "";
                SetBusy(false);
            }
        }

        #endregion

        #region 窗口基础设施

        private void SetBusy(bool busy)
        {
            _busy = busy;
            BrowseBtn.IsEnabled = !busy;
            ScanBtn.IsEnabled = !busy;
            BlockBtn.IsEnabled = !busy;
            RestoreBtn.IsEnabled = !busy;
            SelectAllBtn.IsEnabled = !busy;
            SelectNoneBtn.IsEnabled = !busy;
            FolderPathBox.IsEnabled = !busy;
            RecursiveCheck.IsEnabled = !busy;
            ItemsGrid.IsEnabled = !busy;
            CancelBtn.IsEnabled = busy;
        }

        private async void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_closingConfirmed) return;
            if (_busy)
            {
                e.Cancel = true;
                MessageBox.Show(this, "有操作正在进行，请等待完成或点击[取消]后再关闭。", "NetBlock",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_groupRules.Count == 0) return;

            e.Cancel = true;
            MessageBoxResult answer = MessageBox.Show(this,
                string.Format("仍有 {0} 条 NetBlock 规则在阻止程序联网。\n\n关闭前是否恢复全部联网？\n\n" +
                    "[是] 恢复后退出    [否] 保持阻止并退出    [取消] 返回程序", _groupRules.Count),
                "退出确认", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;

            if (answer == MessageBoxResult.Yes)
            {
                SetBusy(true);
                try
                {
                    RestoreResult result = await Task.Run(() => FirewallService.RestoreGroup(null));
                    Log(string.Format("退出前恢复：删除 {0} 条规则。", result.Removed));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "恢复失败：" + ex.Message +
                        "\n将保持现有规则退出，之后可重新打开本程序恢复。", "NetBlock",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    SetBusy(false);
                }
            }
            _closingConfirmed = true;
            // WPF 禁止在 Closing 事件内重入调用 Close()，
            // 推迟到本次关闭流程展开后再真正关闭
            _ = Dispatcher.BeginInvoke(new Action(Close), DispatcherPriority.Background);
        }

        private void Log(string message)
        {
            _logLines.Enqueue(string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message));
            while (_logLines.Count > 500) _logLines.Dequeue();
            LogBox.Text = string.Join(Environment.NewLine, _logLines);
            LogBox.ScrollToEnd();
        }

        #endregion
    }
}
