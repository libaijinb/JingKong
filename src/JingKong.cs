using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace JingKong
{
    internal static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal;
            public UIntPtr CommitLimit;
            public UIntPtr CommitPeak;
            public UIntPtr PhysicalTotal;
            public UIntPtr PhysicalAvailable;
            public UIntPtr SystemCache;
            public UIntPtr KernelTotal;
            public UIntPtr KernelPaged;
            public UIntPtr KernelNonpaged;
            public UIntPtr PageSize;
            public uint HandleCount;
            public uint ProcessCount;
            public uint ThreadCount;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        public static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

        [DllImport("psapi.dll", SetLastError = true)]
        public static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint PROCESS_SET_QUOTA = 0x0100;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
    }

    public class AppGroupItem
    {
        public string GroupKey;
        public string DisplayName;
        public List<int> Pids = new List<int>();
        public double TotalWorkingSetMB;
        public bool DefaultChecked;
        public bool IsOffice;
    }

    public class PillRefs
    {
        public Border PillBorder;
        public Border Dot;
        public TextBlock Title;
        public bool IsActive;
    }

    public class MainWindow : Window
    {
        private readonly string _baseDir;
        private readonly bool _isAdmin;
        private readonly DispatcherTimer _timer;
        private bool _isBusy;

        private TextBlock _usedNumText;
        private TextBlock _availNumText;
        private ColumnDefinition _segAppsCol;
        private ColumnDefinition _segKernelCol;
        private ColumnDefinition _segCacheCol;
        private ColumnDefinition _segFreeCol;
        private TextBlock _subMetricsText;

        private Button _boostBtn;
        private Button _wipeBtn;

        private TextBlock _listCountText;
        private StackPanel _appListPanel;
        private Button _selectAllBtn;

        private Button _vbsFootBtn;
        private bool _vbsBootEnabled;
        private TextBlock _statusText;

        private readonly Dictionary<string, bool> _userCheckOverrides = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private List<AppGroupItem> _currentDetectedGroups = new List<AppGroupItem>();
        private readonly Dictionary<string, PillRefs> _pills = new Dictionary<string, PillRefs>();

        private static readonly Dictionary<string, string> CleanNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "QQLive", "腾讯视频" },
            { "WeGame", "WeGame" },
            { "WeGameApps", "WeGame 组件" },
            { "Tabbit", "Tabbit" },
            { "Quark", "夸克" },
            { "Weixin", "微信" },
            { "WeChat", "微信" },
            { "QQ", "QQ" },
            { "BaiduNetdisk", "百度网盘" },
            { "Microsoft OneDrive", "OneDrive" },
            { "OneDrive", "OneDrive" },
            { "antigravity", "Antigravity" },
            { "Antigravity IDE", "Antigravity IDE" },
            { "Obsidian", "Obsidian" },
            { "Microsoft VS Code", "VS Code" },
            { "Wireshark", "Wireshark" },
            { "Steam", "Steam" },
            { "GameViewer", "UU 远程" },
            { "PcContinuity", "小米互联" },
            { "LDPlayer", "雷电模拟器" },
            { "LDPlayer9", "雷电模拟器" },
            { "LDPlayer14", "雷电模拟器" },
            { "leidian", "雷电模拟器" },
            { "Google", "Chrome" },
            { "Netease", "网易云音乐" },
            { "CloudMusic", "网易云音乐" },
            { "DingTalk", "钉钉" },
            { "Feishu", "飞书" }
        };

        private const string XamlLayout = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
      Background='#101318'>
  <Grid.Resources>
    <Style x:Key='BoostBtnStyle' TargetType='Button'>
      <Setter Property='Background' Value='#1D2432'/>
      <Setter Property='Foreground' Value='#DCE5F5'/>
      <Setter Property='BorderBrush' Value='#2C364A'/>
      <Setter Property='BorderThickness' Value='1'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FontFamily' Value='Microsoft YaHei UI'/>
      <Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='FontSize' Value='13.5'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='9' Padding='{TemplateBinding Padding}'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'>
                <Setter TargetName='bd' Property='Background' Value='#263042'/>
                <Setter TargetName='bd' Property='BorderBrush' Value='#3D4C68'/>
              </Trigger>
              <Trigger Property='IsPressed' Value='True'>
                <Setter TargetName='bd' Property='Background' Value='#181E2A'/>
              </Trigger>
              <Trigger Property='IsEnabled' Value='False'>
                <Setter Property='Opacity' Value='0.4'/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key='WipeBtnStyle' TargetType='Button'>
      <Setter Property='Background' Value='#2F6FEB'/>
      <Setter Property='Foreground' Value='#FFFFFF'/>
      <Setter Property='BorderThickness' Value='0'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FontFamily' Value='Microsoft YaHei UI'/>
      <Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='FontSize' Value='13.5'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border x:Name='bd' Background='{TemplateBinding Background}' CornerRadius='9' Padding='{TemplateBinding Padding}'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'>
                <Setter TargetName='bd' Property='Background' Value='#3C7BF6'/>
              </Trigger>
              <Trigger Property='IsPressed' Value='True'>
                <Setter TargetName='bd' Property='Background' Value='#245AC4'/>
              </Trigger>
              <Trigger Property='IsEnabled' Value='False'>
                <Setter Property='Opacity' Value='0.4'/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key='TextLinkBtn' TargetType='Button'>
      <Setter Property='Background' Value='Transparent'/>
      <Setter Property='Foreground' Value='#687488'/>
      <Setter Property='BorderThickness' Value='0'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FontFamily' Value='Microsoft YaHei UI'/>
      <Setter Property='FontSize' Value='11.5'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border Background='Transparent' Padding='{TemplateBinding Padding}'>
              <ContentPresenter VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'>
                <Setter Property='Foreground' Value='#C5D0E2'/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key='ChromeBtn' TargetType='Button'>
      <Setter Property='Background' Value='Transparent'/>
      <Setter Property='Foreground' Value='#6D788C'/>
      <Setter Property='Width' Value='32'/>
      <Setter Property='Height' Value='26'/>
      <Setter Property='BorderThickness' Value='0'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border x:Name='bd' Background='{TemplateBinding Background}' CornerRadius='6'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'>
                <Setter TargetName='bd' Property='Background' Value='#1E2430'/>
                <Setter Property='Foreground' Value='#EDF2FA'/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Grid.Resources>

  <Border BorderBrush='#1E2430' BorderThickness='1' Padding='26,18,26,16'>
    <Grid>
      <Grid.RowDefinitions>
        <RowDefinition Height='Auto'/>
        <RowDefinition Height='Auto'/>
        <RowDefinition Height='*'/>
        <RowDefinition Height='Auto'/>
        <RowDefinition Height='Auto'/>
      </Grid.RowDefinitions>

      <!-- Row 0: Quiet Minimal Header -->
      <Grid x:Name='TitleBar' Grid.Row='0' Margin='0,0,0,20' Background='Transparent'>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='*'/>
          <ColumnDefinition Width='Auto'/>
        </Grid.ColumnDefinitions>
        <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
          <TextBlock Text='净 空' FontFamily='Microsoft YaHei UI' FontSize='15' FontWeight='Bold' Foreground='#EDF2FA' VerticalAlignment='Center'/>
          <Border x:Name='AdminDot' Width='6' Height='6' CornerRadius='3' Background='#3FB984' Margin='10,1,0,0' VerticalAlignment='Center' Cursor='Hand' ToolTip='管理员权限已就绪'/>
        </StackPanel>
        <StackPanel Grid.Column='1' Orientation='Horizontal' WindowChrome.IsHitTestVisibleInChrome='True'>
          <Button x:Name='MinBtn' Style='{StaticResource ChromeBtn}' Content='—' FontSize='11' Margin='0,0,4,0'/>
          <Button x:Name='CloseBtn' Style='{StaticResource ChromeBtn}' Content='✕' FontSize='11'/>
        </StackPanel>
      </Grid>

      <!-- Row 1: Sculptural Memory Hero -->
      <StackPanel Grid.Row='1' Margin='0,0,0,22'>
        <Grid Margin='0,0,0,12'>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='Auto'/>
          </Grid.ColumnDefinitions>
          <StackPanel Orientation='Horizontal' VerticalAlignment='Bottom'>
            <TextBlock x:Name='UsedNumText' Text='0.00' FontFamily='Bahnschrift, Cascadia Mono, Segoe UI' FontSize='36' FontWeight='Light' Foreground='#F4F7FC'/>
            <TextBlock Text='GB 已用' FontFamily='Microsoft YaHei UI' FontSize='12' Foreground='#687488' Margin='8,0,0,6' VerticalAlignment='Bottom'/>
          </StackPanel>
          <StackPanel Grid.Column='1' Orientation='Horizontal' VerticalAlignment='Bottom'>
            <TextBlock x:Name='AvailNumText' Text='0.00' FontFamily='Bahnschrift, Cascadia Mono, Segoe UI' FontSize='26' FontWeight='Light' Foreground='#3FB984' VerticalAlignment='Bottom'/>
            <TextBlock Text='GB 留白' FontFamily='Microsoft YaHei UI' FontSize='12' Foreground='#5D9E82' Margin='6,0,0,4' VerticalAlignment='Bottom'/>
          </StackPanel>
        </Grid>

        <!-- Minimal 5px Hairline Bar -->
        <Border Background='#181D26' CornerRadius='2.5' Height='5' ClipToBounds='True' Margin='0,0,0,9'>
          <Grid>
            <Grid.ColumnDefinitions>
              <ColumnDefinition x:Name='SegAppsCol' Width='3*'/>
              <ColumnDefinition x:Name='SegKernelCol' Width='1.5*'/>
              <ColumnDefinition x:Name='SegCacheCol' Width='1*'/>
              <ColumnDefinition x:Name='SegFreeCol' Width='4.5*'/>
            </Grid.ColumnDefinitions>
            <Border Grid.Column='0' Background='#3B82F6' Margin='0,0,1.5,0'/>
            <Border Grid.Column='1' Background='#7C83FD' Margin='0,0,1.5,0'/>
            <Border Grid.Column='2' Background='#3E4A5E' Margin='0,0,1.5,0'/>
            <Border Grid.Column='3' Background='Transparent'/>
          </Grid>
        </Border>

        <TextBlock x:Name='SubMetricsText' Text='应用 --G  ·  内核 --G  ·  缓存 --G' FontFamily='Microsoft YaHei UI' FontSize='11' Foreground='#5F6B7E' Margin='1,0,0,18'/>

        <!-- Dual Action Pair -->
        <Grid>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='12'/>
            <ColumnDefinition Width='1.25*'/>
          </Grid.ColumnDefinitions>
          <Button x:Name='BoostBtn' Grid.Column='0' Style='{StaticResource BoostBtnStyle}' Padding='0,11' Content='瞬时释压' ToolTip='不关软件，压缩全系统后台冷内存'/>
          <Button x:Name='WipeBtn' Grid.Column='2' Style='{StaticResource WipeBtnStyle}' Padding='0,11' Content='清场入局' ToolTip='强关下方勾选的全部驻留程序并深度释压'/>
        </Grid>
      </StackPanel>

      <!-- Row 2: Clean Breathable Resident List -->
      <Grid Grid.Row='2' Margin='0,0,0,18'>
        <Grid.RowDefinitions>
          <RowDefinition Height='Auto'/>
          <RowDefinition Height='*'/>
        </Grid.RowDefinitions>
        <Grid Grid.Row='0' Margin='2,0,2,8'>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='Auto'/>
          </Grid.ColumnDefinitions>
          <TextBlock x:Name='ListCountText' Text='驻留' FontFamily='Microsoft YaHei UI' FontSize='11.5' Foreground='#687488' VerticalAlignment='Center'/>
          <Button x:Name='SelectAllBtn' Grid.Column='1' Style='{StaticResource TextLinkBtn}' Content='全选' Padding='4,0'/>
        </Grid>

        <Border Grid.Row='1' Background='#141820' BorderBrush='#1D2330' BorderThickness='1' CornerRadius='10' Padding='8,6'>
          <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
            <StackPanel x:Name='AppListPanel'/>
          </ScrollViewer>
        </Border>
      </Grid>

      <!-- Row 3: 4 Minimalist On-Demand Capsules -->
      <StackPanel Grid.Row='3' Margin='0,0,0,16'>
        <TextBlock Text='随启' FontFamily='Microsoft YaHei UI' FontSize='11.5' Foreground='#687488' Margin='2,0,0,8'/>
        <UniformGrid x:Name='PillGrid' Rows='1' Columns='4'/>
      </StackPanel>

      <!-- Row 4: Whisper Footer -->
      <Grid Grid.Row='4' Margin='2,0,2,0'>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='*'/>
          <ColumnDefinition Width='Auto'/>
        </Grid.ColumnDefinitions>
        <TextBlock x:Name='StatusText' Text='静候指令' FontFamily='Microsoft YaHei UI' FontSize='11.5' Foreground='#687488' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>
        <StackPanel Grid.Column='1' Orientation='Horizontal'>
          <Button x:Name='VbsFootBtn' Style='{StaticResource TextLinkBtn}' Content='VBS · 已关' Padding='6,2' Margin='0,0,8,0' ToolTip='点击切换开机 VBS 虚拟化底座'/>
          <Button x:Name='RollbackBtn' Style='{StaticResource TextLinkBtn}' Content='回滚' Padding='4,2' ToolTip='恢复上次清理前的服务状态'/>
        </StackPanel>
      </Grid>
    </Grid>
  </Border>
</Grid>";

        public MainWindow(string baseDir)
        {
            _baseDir = baseDir;
            _isAdmin = CheckIsAdmin();

            Title = "净空 · JingKong";
            Width = 446;
            Height = 588;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#101318"));

            WindowChrome chrome = new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(4),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0)
            };
            WindowChrome.SetWindowChrome(this, chrome);

            FrameworkElement root = (FrameworkElement)XamlReader.Parse(XamlLayout);
            Content = root;

            BindControls(root);
            BuildPills((UniformGrid)root.FindName("PillGrid"));

            SourceInitialized += OnSourceInitialized;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _timer.Tick += delegate { if (!_isBusy) RefreshLiveMetrics(); };
            _timer.Start();

            RefreshLiveMetrics();
            Task.Delay(1200).ContinueWith(delegate { TrimSelfWorkingSet(); });
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int roundPref = 2;
            NativeMethods.DwmSetWindowAttribute(hwnd, 33, ref roundPref, sizeof(int));
            int darkTheme = 1;
            NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref darkTheme, sizeof(int));
        }

        private void BindControls(FrameworkElement root)
        {
            Grid titleBar = (Grid)root.FindName("TitleBar");
            titleBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            ((Button)root.FindName("MinBtn")).Click += delegate { WindowState = WindowState.Minimized; };
            ((Button)root.FindName("CloseBtn")).Click += delegate { Close(); };

            Border adminDot = (Border)root.FindName("AdminDot");
            if (!_isAdmin)
            {
                adminDot.Background = BrushFromHex("#F5A623");
                adminDot.ToolTip = "当前非管理员模式 · 点击提权";
                adminDot.MouseLeftButtonUp += delegate { RelaunchAsAdmin(); };
            }

            _usedNumText = (TextBlock)root.FindName("UsedNumText");
            _availNumText = (TextBlock)root.FindName("AvailNumText");
            _segAppsCol = (ColumnDefinition)root.FindName("SegAppsCol");
            _segKernelCol = (ColumnDefinition)root.FindName("SegKernelCol");
            _segCacheCol = (ColumnDefinition)root.FindName("SegCacheCol");
            _segFreeCol = (ColumnDefinition)root.FindName("SegFreeCol");
            _subMetricsText = (TextBlock)root.FindName("SubMetricsText");

            _boostBtn = (Button)root.FindName("BoostBtn");
            _boostBtn.Click += delegate { ExecuteBoostOnly(); };

            _wipeBtn = (Button)root.FindName("WipeBtn");
            _wipeBtn.Click += delegate { ExecuteGameWipe(); };

            _listCountText = (TextBlock)root.FindName("ListCountText");
            _appListPanel = (StackPanel)root.FindName("AppListPanel");
            _selectAllBtn = (Button)root.FindName("SelectAllBtn");
            _selectAllBtn.Click += delegate { ToggleSelectAllDetected(); };

            _vbsFootBtn = (Button)root.FindName("VbsFootBtn");
            _vbsFootBtn.Click += delegate { ToggleVbsBoot(); };

            _statusText = (TextBlock)root.FindName("StatusText");

            ((Button)root.FindName("RollbackBtn")).Click += delegate
            {
                MessageBoxResult res = MessageBox.Show(
                    this,
                    "是否恢复最近一次清理前的后台服务与驱动自启设置？",
                    "回滚",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes) RunRollbackScript();
            };
        }

        private void BuildPills(UniformGrid grid)
        {
            AddPill(grid, "uu", "UU 远程", 0);
            AddPill(grid, "mi", "小米互联", 1);
            AddPill(grid, "ld", "雷电", 2);
            AddPill(grid, "vm", "VMware", 3);
        }

        private void AddPill(UniformGrid grid, string key, string label, int idx)
        {
            Border pill = new Border
            {
                Background = BrushFromHex("#151922"),
                BorderBrush = BrushFromHex("#202736"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(0, 8, 0, 8),
                Margin = new Thickness(idx == 0 ? 0 : 4, 0, idx == 3 ? 0 : 4, 0),
                Cursor = Cursors.Hand
            };

            StackPanel row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            Border dot = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = BrushFromHex("#434D5E"),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            TextBlock txt = new TextBlock
            {
                Text = label,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12,
                Foreground = BrushFromHex("#8D99AD"),
                VerticalAlignment = VerticalAlignment.Center
            };

            row.Children.Add(dot);
            row.Children.Add(txt);
            pill.Child = row;

            string captured = key;
            pill.MouseLeftButtonUp += delegate { if (!_isBusy) ToggleSingleApp(captured); };

            grid.Children.Add(pill);
            _pills[key] = new PillRefs { PillBorder = pill, Dot = dot, Title = txt };
        }

        // Dynamic auto-discovery from Windows Uninstall registry + standard Program Files paths (Zero hardcoded drive letters!)
        private static string FindInstalledExe(string[] regNameKeywords, string exeFileName, string[] fallbackSubPaths)
        {
            string[] uninstallRoots = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };

            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                foreach (string rootPath in uninstallRoots)
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                        using (RegistryKey uninstall = baseKey.OpenSubKey(rootPath))
                        {
                            if (uninstall == null) continue;
                            foreach (string sub in uninstall.GetSubKeyNames())
                            {
                                using (RegistryKey item = uninstall.OpenSubKey(sub))
                                {
                                    if (item == null) continue;
                                    string dn = item.GetValue("DisplayName") as string;
                                    if (string.IsNullOrEmpty(dn)) continue;
                                    bool matched = regNameKeywords.Any(k => dn.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
                                    if (!matched) continue;

                                    string loc = item.GetValue("InstallLocation") as string;
                                    if (!string.IsNullOrEmpty(loc))
                                    {
                                        string candidate = Path.Combine(loc.Trim('"'), exeFileName);
                                        if (File.Exists(candidate)) return candidate;
                                    }
                                    string icon = item.GetValue("DisplayIcon") as string;
                                    if (!string.IsNullOrEmpty(icon))
                                    {
                                        string clean = icon.Split(',')[0].Trim('"', ' ');
                                        if (File.Exists(clean) && Path.GetFileName(clean).Equals(exeFileName, StringComparison.OrdinalIgnoreCase))
                                            return clean;
                                        string dir = Path.GetDirectoryName(clean);
                                        if (!string.IsNullOrEmpty(dir))
                                        {
                                            string candidate = Path.Combine(dir, exeFileName);
                                            if (File.Exists(candidate)) return candidate;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                foreach (string rel in fallbackSubPaths)
                {
                    string full = Path.Combine(drive.RootDirectory.FullName, rel, exeFileName);
                    if (File.Exists(full)) return full;
                }
            }
            return null;
        }

        private static string GetProcessPathFast(int pid)
        {
            IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int cap = sb.Capacity;
                if (NativeMethods.QueryFullProcessImageName(h, 0, sb, ref cap))
                    return sb.ToString();
                return "";
            }
            finally
            {
                NativeMethods.CloseHandle(h);
            }
        }

        private static bool IsSystemOrHardwareProtected(string procName, string fullPath, int sessionId)
        {
            if (sessionId == 0) return true;
            if (procName.StartsWith("JingKong", StringComparison.OrdinalIgnoreCase) ||
                procName.StartsWith("净空", StringComparison.OrdinalIgnoreCase)) return true;

            string[] coreNames = new[]
            {
                "System", "Idle", "Registry", "Memory Compression", "Secure System",
                "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
                "dwm", "explorer", "sihost", "taskhostw", "conhost", "dllhost", "fontdrvhost",
                "ctfmon", "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost",
                "ShellHost", "SearchHost", "SearchIndexer", "RuntimeBroker", "ApplicationFrameHost",
                "SystemSettings", "Taskmgr", "LockApp", "SecurityHealthSystray", "SecurityHealthService",
                "MsMpEng", "MpDefenderCoreService", "NisSrv", "audiodg", "WmiPrvSE", "spoolsv",
                "backgroundTaskHost", "MoNotificationUx", "AppActions", "OpenWith", "UserOOBEBroker",
                "powershell", "pwsh", "cmd",
                // OEM Hardware / Fan / GPU Control
                "GCUService", "GCUBridge", "CreatorTray", "CreatorCenter", "ControlCenterU", "GamingCenterU",
                "ArmouryCrate", "LegionZone", "OMENCommandCenter",
                "NVDisplay.Container", "NVIDIA Web Helper", "NVIDIA Share", "nvcontainer", "nvsphelper64",
                "RtkAudUService64", "igfxEM", "igfxTray",
                // Anti-cheat & Network Proxy Core
                "ACE-Tray", "SGuard64", "SGuardSvc64", "vgc", "vgtray",
                "clash-verge", "verge-mihomo", "clash-verge-service", "mihomo",
                "msedgewebview2"
            };
            foreach (string cn in coreNames)
            {
                if (procName.Equals(cn, StringComparison.OrdinalIgnoreCase)) return true;
            }

            if (string.IsNullOrEmpty(fullPath)) return false;
            if (fullPath.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.StartsWith(@"C:\Program Files\OEM\", StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.StartsWith(@"C:\Program Files\AntiCheatExpert\", StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.StartsWith(@"C:\Program Files\NVIDIA Corporation\", StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.StartsWith(@"C:\ProgramData\Microsoft\Windows Defender\", StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.IndexOf(@"\EdgeWebView\", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (fullPath.StartsWith(@"C:\Program Files\WindowsApps\MicrosoftWindows.", StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.StartsWith(@"C:\Program Files\WindowsApps\Microsoft.UI.", StringComparison.OrdinalIgnoreCase)) return true;
            if (fullPath.StartsWith(@"C:\Program Files\WindowsApps\NVIDIACorp.", StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        private static void ClassifyAppGroup(string procName, string fullPath, out string groupKey, out string displayName, out bool defaultChecked, out bool isOffice)
        {
            isOffice = false;
            defaultChecked = true;

            string[] officeExes = new[] { "WINWORD", "EXCEL", "POWERPNT" };
            foreach (string ox in officeExes)
            {
                if (procName.Equals(ox, StringComparison.OrdinalIgnoreCase))
                {
                    groupKey = "MicrosoftOffice";
                    displayName = "Office 文档";
                    defaultChecked = false;
                    isOffice = true;
                    return;
                }
            }

            if (fullPath.IndexOf(@"\antigravity\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                procName.Equals("Antigravity", StringComparison.OrdinalIgnoreCase) ||
                procName.Equals("language_server", StringComparison.OrdinalIgnoreCase))
            {
                groupKey = "Antigravity";
                displayName = "Antigravity";
                defaultChecked = false;
                return;
            }
            if (fullPath.IndexOf(@"OpenAI.Codex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                procName.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase) ||
                procName.Equals("codex", StringComparison.OrdinalIgnoreCase))
            {
                groupKey = "ChatGPT_Codex";
                displayName = "ChatGPT";
                defaultChecked = false;
                return;
            }
            if (procName.IndexOf("Shipping", StringComparison.OrdinalIgnoreCase) >= 0 ||
                procName.IndexOf("DeltaForce", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                groupKey = "ActiveGame_" + procName;
                displayName = procName;
                defaultChecked = false;
                return;
            }

            if (fullPath.IndexOf("Microsoft.ScreenSketch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                procName.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase))
            {
                groupKey = "SnippingTool";
                displayName = "截图工具";
                return;
            }
            if (fullPath.IndexOf("WidgetsPlatform", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fullPath.IndexOf("StartExperiences", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fullPath.IndexOf("WebExperience", StringComparison.OrdinalIgnoreCase) >= 0 ||
                procName.StartsWith("Widget", StringComparison.OrdinalIgnoreCase))
            {
                groupKey = "WinWidgets";
                displayName = "桌面小组件";
                return;
            }
            if (fullPath.IndexOf("YourPhone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                procName.Equals("PhoneExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                procName.StartsWith("CrossDevice", StringComparison.OrdinalIgnoreCase))
            {
                groupKey = "PhoneLink";
                displayName = "手机连接";
                return;
            }
            if (fullPath.IndexOf("OfficePLUS", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                groupKey = "OfficePLUS";
                displayName = "OfficePLUS";
                return;
            }
            if (procName.Equals("wegame", StringComparison.OrdinalIgnoreCase) ||
                procName.Equals("wegame_env", StringComparison.OrdinalIgnoreCase) ||
                procName.Equals("tcls_core", StringComparison.OrdinalIgnoreCase) ||
                procName.Equals("TASLogin", StringComparison.OrdinalIgnoreCase) ||
                procName.Equals("browser", StringComparison.OrdinalIgnoreCase))
            {
                groupKey = "Folder_WeGame";
                displayName = "WeGame";
                return;
            }
            if (procName.Equals("ONENOTEM", StringComparison.OrdinalIgnoreCase))
            {
                groupKey = "OneNoteQuick";
                displayName = "OneNote 驻留";
                return;
            }

            string[] segments = fullPath.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string seg in segments)
            {
                string clean;
                if (CleanNames.TryGetValue(seg, out clean))
                {
                    groupKey = "Folder_" + seg;
                    displayName = clean;
                    return;
                }
            }

            string folderKey = segments.Length >= 2 ? (segments[0] + "\\" + segments[1]) : procName;
            if (segments.Length >= 3 &&
                (segments[1].Equals("Program Files", StringComparison.OrdinalIgnoreCase) ||
                 segments[1].Equals("Program Files (x86)", StringComparison.OrdinalIgnoreCase) ||
                 segments[1].Equals("Users", StringComparison.OrdinalIgnoreCase)))
            {
                folderKey = segments.Length >= 4 && segments[1].Equals("Users", StringComparison.OrdinalIgnoreCase)
                    ? segments[segments.Length - 2]
                    : segments[2];
            }

            string desc = procName;
            try
            {
                if (!string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
                {
                    FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(fullPath);
                    if (!string.IsNullOrWhiteSpace(fvi.ProductName) &&
                        fvi.ProductName.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        desc = fvi.ProductName.Trim();
                    }
                    else if (!string.IsNullOrWhiteSpace(fvi.FileDescription))
                    {
                        desc = fvi.FileDescription.Trim();
                    }
                }
            }
            catch { }

            groupKey = "App_" + folderKey;
            displayName = desc;
        }

        private void RefreshLiveMetrics()
        {
            int myPid = Process.GetCurrentProcess().Id;

            Task.Run(delegate
            {
                NativeMethods.PERFORMANCE_INFORMATION perf;
                perf.cb = (uint)Marshal.SizeOf(typeof(NativeMethods.PERFORMANCE_INFORMATION));
                if (!NativeMethods.GetPerformanceInfo(out perf, perf.cb)) return;

                double pageBytes = (double)perf.PageSize.ToUInt64();
                double totalGB = (perf.PhysicalTotal.ToUInt64() * pageBytes) / 1073741824.0;
                double availGB = (perf.PhysicalAvailable.ToUInt64() * pageBytes) / 1073741824.0;
                double usedGB = Math.Max(0.0, totalGB - availGB);

                double kernelGB = (perf.KernelTotal.ToUInt64() * pageBytes) / 1073741824.0;
                double cacheGB = Math.Min((perf.SystemCache.ToUInt64() * pageBytes) / 1073741824.0, Math.Max(0.2, usedGB * 0.18));
                double appsGB = Math.Max(0.2, usedGB - kernelGB - cacheGB);

                Process[] procs = Process.GetProcesses();
                HashSet<string> procNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, AppGroupItem> groups = new Dictionary<string, AppGroupItem>(StringComparer.OrdinalIgnoreCase);

                foreach (Process p in procs)
                {
                    try
                    {
                        string pName = p.ProcessName;
                        procNames.Add(pName);

                        int sess = p.SessionId;
                        if (sess > 0 && p.Id != myPid)
                        {
                            string path = GetProcessPathFast(p.Id);
                            if (!IsSystemOrHardwareProtected(pName, path, sess))
                            {
                                string gKey, dName;
                                bool defCheck, isOff;
                                ClassifyAppGroup(pName, path, out gKey, out dName, out defCheck, out isOff);

                                AppGroupItem item;
                                if (!groups.TryGetValue(gKey, out item))
                                {
                                    item = new AppGroupItem
                                    {
                                        GroupKey = gKey,
                                        DisplayName = dName,
                                        DefaultChecked = defCheck,
                                        IsOffice = isOff
                                    };
                                    groups[gKey] = item;
                                }
                                item.Pids.Add(p.Id);
                                item.TotalWorkingSetMB += p.WorkingSet64 / 1048576.0;
                            }
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }

                List<AppGroupItem> sortedGroups = groups.Values
                    .Where(g => g.TotalWorkingSetMB >= 3.0)
                    .OrderByDescending(g => g.TotalWorkingSetMB)
                    .ToList();

                HashSet<string> runningDrivers = GetRunningDriverNames();
                bool uuActive = procNames.Any(n => n.StartsWith("GameViewer", StringComparison.OrdinalIgnoreCase)) || IsServiceRunning("GameViewerService");
                bool miActive = procNames.Contains("MiPcContinuity") || procNames.Contains("MiScreenShare") || procNames.Contains("MiCloud");
                bool ldActive = procNames.Contains("dnplayer") || procNames.Contains("Ld9BoxHeadless") || runningDrivers.Contains("Ld9BoxSup");
                bool vmActive = procNames.Contains("vmware") || procNames.Contains("vmware-vmx") || runningDrivers.Contains("vmx86");
                bool vbsBootOn = ReadVbsBootEnabled();

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_isBusy) return;

                    _usedNumText.Text = string.Format("{0:F2}", usedGB);
                    _availNumText.Text = string.Format("{0:F2}", availGB);

                    _segAppsCol.Width = new GridLength(Math.Max(0.05, appsGB), GridUnitType.Star);
                    _segKernelCol.Width = new GridLength(Math.Max(0.05, kernelGB), GridUnitType.Star);
                    _segCacheCol.Width = new GridLength(Math.Max(0.05, cacheGB), GridUnitType.Star);
                    _segFreeCol.Width = new GridLength(Math.Max(0.05, availGB), GridUnitType.Star);

                    _subMetricsText.Text = string.Format("应用 {0:F1}G   ·   内核 {1:F2}G   ·   缓存 {2:F1}G", appsGB, kernelGB, cacheGB);

                    RenderDetectedAppList(sortedGroups);

                    UpdatePillVisual("uu", uuActive);
                    UpdatePillVisual("mi", miActive);
                    UpdatePillVisual("ld", ldActive);
                    UpdatePillVisual("vm", vmActive);

                    _vbsBootEnabled = vbsBootOn;
                    _vbsFootBtn.Content = vbsBootOn ? "VBS · 开启" : "VBS · 已关";
                }));
            });
        }

        private void RenderDetectedAppList(List<AppGroupItem> groups)
        {
            _currentDetectedGroups = groups;
            _appListPanel.Children.Clear();

            if (groups.Count == 0)
            {
                _listCountText.Text = "驻留 · 0";
                TextBlock empty = new TextBlock
                {
                    Text = "万籁俱寂 · 皆已净空",
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 12,
                    Foreground = BrushFromHex("#4E596C"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 48, 0, 48)
                };
                _appListPanel.Children.Add(empty);
                return;
            }

            foreach (AppGroupItem g in groups)
            {
                bool isChecked = _userCheckOverrides.ContainsKey(g.GroupKey)
                    ? _userCheckOverrides[g.GroupKey]
                    : g.DefaultChecked;

                Border row = new Border
                {
                    Background = Brushes.Transparent,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 1, 0, 1)
                };

                Grid gRow = new Grid();
                gRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                CheckBox cb = new CheckBox
                {
                    IsChecked = isChecked,
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand,
                    Foreground = isChecked ? BrushFromHex("#E6ECF5") : BrushFromHex("#7B879B"),
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 12.5,
                    Content = "  " + g.DisplayName
                };

                string mbLabel = g.TotalWorkingSetMB >= 1024.0
                    ? string.Format("{0:F2} GB", g.TotalWorkingSetMB / 1024.0)
                    : string.Format("{0:F0} MB", g.TotalWorkingSetMB);

                TextBlock sizeBlock = new TextBlock
                {
                    Text = mbLabel,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 12,
                    Foreground = isChecked ? BrushFromHex("#93B4F8") : BrushFromHex("#5B6678"),
                    VerticalAlignment = VerticalAlignment.Center
                };

                string keyCopy = g.GroupKey;
                cb.Checked += delegate
                {
                    _userCheckOverrides[keyCopy] = true;
                    cb.Foreground = BrushFromHex("#E6ECF5");
                    sizeBlock.Foreground = BrushFromHex("#93B4F8");
                    UpdateHeaderSummary();
                };
                cb.Unchecked += delegate
                {
                    _userCheckOverrides[keyCopy] = false;
                    cb.Foreground = BrushFromHex("#7B879B");
                    sizeBlock.Foreground = BrushFromHex("#5B6678");
                    UpdateHeaderSummary();
                };

                Grid.SetColumn(cb, 0);
                Grid.SetColumn(sizeBlock, 1);
                gRow.Children.Add(cb);
                gRow.Children.Add(sizeBlock);
                row.Child = gRow;
                _appListPanel.Children.Add(row);
            }

            UpdateHeaderSummary();
        }

        private void UpdateHeaderSummary()
        {
            int count = 0;
            double mb = 0.0;
            foreach (AppGroupItem g in _currentDetectedGroups)
            {
                bool ck = _userCheckOverrides.ContainsKey(g.GroupKey) ? _userCheckOverrides[g.GroupKey] : g.DefaultChecked;
                if (ck) { count++; mb += g.TotalWorkingSetMB; }
            }
            string sizeStr = mb >= 1024.0 ? string.Format("{0:F2} GB", mb / 1024.0) : string.Format("{0:F0} MB", mb);
            _listCountText.Text = count > 0
                ? string.Format("驻留 · 已选 {0} 项 ({1})", count, sizeStr)
                : string.Format("驻留 · {0} 项", _currentDetectedGroups.Count);
        }

        private void ToggleSelectAllDetected()
        {
            if (_currentDetectedGroups.Count == 0) return;
            bool anyUnchecked = false;
            foreach (AppGroupItem g in _currentDetectedGroups)
            {
                bool ck = _userCheckOverrides.ContainsKey(g.GroupKey) ? _userCheckOverrides[g.GroupKey] : g.DefaultChecked;
                if (!ck) { anyUnchecked = true; break; }
            }
            foreach (AppGroupItem g in _currentDetectedGroups)
            {
                _userCheckOverrides[g.GroupKey] = anyUnchecked;
            }
            RenderDetectedAppList(_currentDetectedGroups);
        }

        private static int CompressAllWorkingSets()
        {
            int trimmed = 0;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4) continue;
                    IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_INFORMATION | NativeMethods.PROCESS_SET_QUOTA, false, p.Id);
                    if (h != IntPtr.Zero)
                    {
                        try { if (NativeMethods.EmptyWorkingSet(h)) trimmed++; }
                        finally { NativeMethods.CloseHandle(h); }
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return trimmed;
        }

        private static void TrimSelfWorkingSet()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                NativeMethods.EmptyWorkingSet(Process.GetCurrentProcess().Handle);
            }
            catch { }
        }

        private void ExecuteBoostOnly()
        {
            SetBusy(true, "正在压缩冷内存...");

            Task.Run(delegate
            {
                double beforeAvail = GetAvailableGBNow();
                foreach (string b in new[] { "WidgetBoard", "Widgets", "WidgetService", "MicrosoftStartFeedProvider", "PhoneExperienceHost", "CrossDeviceService", "MSOfficePLUSService" })
                    KillExact(b);

                CompressAllWorkingSets();
                Thread.Sleep(450);
                TrimSelfWorkingSet();

                double gainedMB = Math.Max(0.0, Math.Round((GetAvailableGBNow() - beforeAvail) * 1024.0, 0));
                string msg = gainedMB >= 1024.0
                    ? string.Format("瞬时释压 +{0:F2} GB", gainedMB / 1024.0)
                    : string.Format("瞬时释压 +{0:F0} MB", gainedMB);

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBusy(false, msg);
                    RefreshLiveMetrics();
                }));
            });
        }

        private void ExecuteGameWipe()
        {
            List<AppGroupItem> targets = new List<AppGroupItem>();
            foreach (AppGroupItem g in _currentDetectedGroups)
            {
                bool ck = _userCheckOverrides.ContainsKey(g.GroupKey) ? _userCheckOverrides[g.GroupKey] : g.DefaultChecked;
                if (ck) targets.Add(g);
            }

            SetBusy(true, "正在清场...");

            Task.Run(delegate
            {
                double beforeAvail = GetAvailableGBNow();

                foreach (AppGroupItem grp in targets)
                {
                    foreach (int pid in grp.Pids)
                    {
                        try
                        {
                            using (Process p = Process.GetProcessById(pid))
                            {
                                if (grp.IsOffice && p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow();
                                else p.Kill();
                            }
                        }
                        catch { }
                    }
                }

                Thread.Sleep(300);
                foreach (AppGroupItem grp in targets)
                {
                    if (grp.GroupKey.Equals("Folder_QQLive", StringComparison.OrdinalIgnoreCase))
                        foreach (string q in new[] { "QQLive", "VideoManagerEntry", "QQLiveService", "QQLiveLCService" }) KillExact(q);
                    else if (grp.GroupKey.Equals("Folder_WeGame", StringComparison.OrdinalIgnoreCase) || grp.GroupKey.Equals("Folder_WeGameApps", StringComparison.OrdinalIgnoreCase))
                        foreach (string w in new[] { "wegame", "wegame_env", "tcls_core", "TASLogin", "browser" }) KillExact(w);
                }

                // Also stop idle third-party services & kernel drivers when elevated
                if (_isAdmin)
                {
                    string script = Path.Combine(_baseDir, "scripts", "Kill-Background.ps1");
                    if (!File.Exists(script)) script = Path.Combine(_baseDir, "Kill-Background.ps1");
                    if (File.Exists(script))
                    {
                        RunCmd("powershell.exe", string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -OneClick -Elevated -NoWait", script));
                    }
                    else
                    {
                        // Self-contained standalone fallback when running single EXE from GitHub Releases
                        foreach (string d in new[] { "Ld9BoxSup", "VMnetBridge", "VMnetuserif", "hcmon", "vmx86", "vsock", "vmci" })
                        {
                            RunSc("config " + d + " start= demand");
                            RunSc("stop " + d);
                        }
                    }
                }

                CompressAllWorkingSets();
                Thread.Sleep(500);
                TrimSelfWorkingSet();

                double gainedMB = Math.Max(0.0, Math.Round((GetAvailableGBNow() - beforeAvail) * 1024.0, 0));
                string msg = gainedMB >= 1024.0
                    ? string.Format("清场完成 · 腾出 +{0:F2} GB", gainedMB / 1024.0)
                    : string.Format("清场完成 · 腾出 +{0:F0} MB", gainedMB);

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBusy(false, msg);
                    RefreshLiveMetrics();
                }));
            });
        }

        private void UpdatePillVisual(string key, bool active)
        {
            PillRefs p = _pills[key];
            p.IsActive = active;
            if (active)
            {
                p.Dot.Background = BrushFromHex("#3FB984");
                p.Title.Foreground = BrushFromHex("#E6F4EC");
                p.PillBorder.Background = BrushFromHex("#16231F");
                p.PillBorder.BorderBrush = BrushFromHex("#244237");
            }
            else
            {
                p.Dot.Background = BrushFromHex("#434D5E");
                p.Title.Foreground = BrushFromHex("#7E8A9E");
                p.PillBorder.Background = BrushFromHex("#151922");
                p.PillBorder.BorderBrush = BrushFromHex("#1F2634");
            }
        }

        private void ToggleSingleApp(string key)
        {
            PillRefs pill = _pills[key];
            bool stopping = pill.IsActive;

            if (stopping && key == "vm" && Process.GetProcessesByName("vmware-vmx").Length > 0)
            {
                if (MessageBox.Show(this, "检测到运行中的虚拟机，确定强制停止？", "提醒", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
            }

            if ((stopping || key != "mi") && !EnsureAdminForAction("挂载或卸载服务")) return;

            SetBusy(true, stopping ? "正在休眠..." : "正在唤醒...");

            Task.Run(delegate
            {
                string msg = "";
                try
                {
                    if (key == "uu")
                    {
                        if (stopping) { KillByPrefix("GameViewer"); RunSc("stop GameViewerService"); RunSc("config GameViewerService start= demand"); msg = "UU 远程已休眠"; }
                        else
                        {
                            string exe = FindInstalledExe(new[] { "UU远程", "GameViewer" }, "GameViewer.exe", new[] { @"Program Files\NetEase\GameViewer", @"Program Files (x86)\NetEase\GameViewer", @"GameViewer" });
                            if (exe == null) { msg = "未检测到网易 UU 远程"; }
                            else { RunSc("start GameViewerService"); LaunchExe(exe); msg = "UU 远程已唤醒"; }
                        }
                    }
                    else if (key == "mi")
                    {
                        if (stopping) { foreach (string n in new[] { "MiPcContinuity", "MiScreenShare", "MiCloud", "MiUserLogon", "SSO_Cef_Sub", "RestartAgent" }) KillExact(n); RunSc("stop micont_service"); msg = "小米互联已休眠"; }
                        else
                        {
                            string exe = FindInstalledExe(new[] { "小米互联", "Continuity" }, "Launch.exe", new[] { @"Program Files\MI\PcContinuity", @"Program Files (x86)\MI\PcContinuity" });
                            if (exe == null) { msg = "未检测到小米互联"; }
                            else { RunSc("start micont_service"); LaunchExe(exe); msg = "小米互联已唤醒"; }
                        }
                    }
                    else if (key == "ld")
                    {
                        if (stopping) { foreach (string n in new[] { "dnplayer", "dnmultiplayer", "Ld9BoxHeadless", "LdVBoxHeadless", "Ld9BoxSVC", "ldplayerservice" }) KillExact(n); RunSc("stop LDPlayerSvr"); RunSc("config Ld9BoxSup start= demand"); RunSc("stop Ld9BoxSup"); msg = "雷电已休眠"; }
                        else
                        {
                            string exe = FindInstalledExe(new[] { "雷电模拟器", "LDPlayer" }, "dnplayer.exe", new[] { @"LDPlayer\LDPlayer9", @"leidian\LDPlayer9", @"leidian\LDPlayer14" });
                            if (exe == null) { msg = "未检测到雷电模拟器"; }
                            else { RunSc("start Ld9BoxSup"); RunSc("start LDPlayerSvr"); LaunchExe(exe); msg = "雷电已唤醒"; }
                        }
                    }
                    else if (key == "vm")
                    {
                        if (stopping)
                        {
                            foreach (string n in new[] { "vmware", "vmware-tray", "vmware-vmx", "vmnat", "vmnetdhcp", "vmware-usbarbitrator64", "vmware-authd" }) KillExact(n);
                            foreach (string s in new[] { "VMAuthdService", "VMnetDHCP", "VMware NAT Service", "VMUSBArbService", "VMwareHostd" }) { RunSc("stop \"" + s + "\""); RunSc("config \"" + s + "\" start= demand"); }
                            foreach (string d in new[] { "VMnetBridge", "VMnetuserif", "hcmon", "vmx86", "vsock", "vmci" }) { RunSc("config " + d + " start= demand"); RunSc("stop " + d); }
                            msg = "VMware 已休眠";
                        }
                        else
                        {
                            string exe = FindInstalledExe(new[] { "VMware Workstation" }, "vmware.exe", new[] { @"Program Files (x86)\VMware\VMware Workstation", @"Program Files\VMware\VMware Workstation" });
                            if (exe == null) { msg = "未检测到 VMware Workstation"; }
                            else
                            {
                                foreach (string d in new[] { "vmci", "vsock", "vmx86", "hcmon", "VMnetuserif", "VMnetBridge" }) RunSc("start " + d);
                                foreach (string s in new[] { "VMAuthdService", "VMnetDHCP", "VMware NAT Service", "VMUSBArbService" }) RunSc("start \"" + s + "\"");
                                LaunchExe(exe);
                                msg = "VMware 已唤醒";
                            }
                        }
                    }
                }
                catch (Exception ex) { msg = ex.Message; }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBusy(false, msg);
                    RefreshLiveMetrics();
                }));
            });
        }

        private void ToggleVbsBoot()
        {
            if (!EnsureAdminForAction("切换 VBS")) return;
            bool turnOff = _vbsBootEnabled;
            SetBusy(true, "正在切换 VBS...");

            Task.Run(delegate
            {
                string msg;
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey key = baseKey.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard"))
                    {
                        if (key != null) key.SetValue("EnableVirtualizationBasedSecurity", turnOff ? 0 : 1, RegistryValueKind.DWord);
                    }
                    RunCmd("bcdedit.exe", turnOff ? "/set hypervisorlaunchtype off" : "/set hypervisorlaunchtype auto");
                    msg = turnOff ? "VBS 已设为关（重启生效）" : "VBS 已设为开（重启生效）";
                }
                catch (Exception ex) { msg = ex.Message; }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBusy(false, msg);
                    RefreshLiveMetrics();
                }));
            });
        }

        private void RunRollbackScript()
        {
            if (!EnsureAdminForAction("回滚")) return;
            string script = Path.Combine(_baseDir, "scripts", "Restore-Background.ps1");
            if (!File.Exists(script)) script = Path.Combine(_baseDir, "Restore-Background.ps1");

            SetBusy(true, "正在回滚...");
            Task.Run(delegate
            {
                if (File.Exists(script))
                {
                    RunCmd("powershell.exe", string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -NonInteractive -Elevated", script));
                }
                else
                {
                    foreach (string d in new[] { "Ld9BoxSup", "VMnetBridge", "VMnetuserif", "hcmon", "vmx86" }) RunSc("config " + d + " start= auto");
                    foreach (string d in new[] { "vmci", "vsock" }) RunSc("config " + d + " start= boot");
                }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBusy(false, "已恢复默认自启设置");
                    RefreshLiveMetrics();
                }));
            });
        }

        private void SetBusy(bool busy, string message)
        {
            _isBusy = busy;
            _boostBtn.IsEnabled = !busy;
            _wipeBtn.IsEnabled = !busy;
            _selectAllBtn.IsEnabled = !busy;
            _vbsFootBtn.IsEnabled = !busy;
            if (!string.IsNullOrEmpty(message)) _statusText.Text = message;
        }

        private bool EnsureAdminForAction(string reason)
        {
            if (_isAdmin) return true;
            if (MessageBox.Show(this, reason + "需管理员权限，立即提权打开？", "提权", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                RelaunchAsAdmin();
            return false;
        }

        private void RelaunchAsAdmin()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Process.GetCurrentProcess().MainModule.FileName,
                    UseShellExecute = true,
                    Verb = "runas"
                });
                Application.Current.Shutdown();
            }
            catch { }
        }

        private static double GetAvailableGBNow()
        {
            NativeMethods.PERFORMANCE_INFORMATION perf;
            perf.cb = (uint)Marshal.SizeOf(typeof(NativeMethods.PERFORMANCE_INFORMATION));
            if (!NativeMethods.GetPerformanceInfo(out perf, perf.cb)) return 0.0;
            return (perf.PhysicalAvailable.ToUInt64() * (double)perf.PageSize.ToUInt64()) / 1073741824.0;
        }

        private static HashSet<string> GetRunningDriverNames()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (ServiceController d in ServiceController.GetDevices())
                {
                    try { if (d.Status == ServiceControllerStatus.Running) set.Add(d.ServiceName); }
                    catch { }
                    finally { d.Dispose(); }
                }
            }
            catch { }
            return set;
        }

        private static bool IsServiceRunning(string name)
        {
            try
            {
                using (ServiceController sc = new ServiceController(name))
                    return sc.Status == ServiceControllerStatus.Running;
            }
            catch { return false; }
        }

        private static bool ReadVbsBootEnabled()
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard"))
                {
                    if (key == null) return false;
                    object val = key.GetValue("EnableVirtualizationBasedSecurity");
                    return val != null && Convert.ToInt32(val) != 0;
                }
            }
            catch { return false; }
        }

        private static void KillExact(string procName)
        {
            foreach (Process p in Process.GetProcessesByName(procName))
            {
                try { p.Kill(); } catch { } finally { p.Dispose(); }
            }
        }

        private static void KillByPrefix(string prefix)
        {
            foreach (Process p in Process.GetProcesses())
            {
                try { if (p.ProcessName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) p.Kill(); }
                catch { }
                finally { p.Dispose(); }
            }
        }

        private static void LaunchExe(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("未找到：" + path);
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                WorkingDirectory = Path.GetDirectoryName(path),
                UseShellExecute = true
            });
        }

        private static void RunSc(string args)
        {
            RunCmd("sc.exe", args);
        }

        private static void RunCmd(string exe, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (Process p = Process.Start(psi))
            {
                if (p != null) p.WaitForExit(45000);
            }
        }

        private static bool CheckIsAdmin()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            bool isSelfTest = args != null && args.Contains("--self-test");

            if (!isSelfTest)
            {
                int myId = Process.GetCurrentProcess().Id;
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id != myId && (p.ProcessName.StartsWith("JingKong", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("净空", StringComparison.OrdinalIgnoreCase)))
                            p.Kill();
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }

            if (isSelfTest)
            {
                Application testApp = new Application();
                MainWindow w = new MainWindow(exeDir);
                w.ContentRendered += delegate
                {
                    DispatcherTimer closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
                    closeTimer.Tick += delegate
                    {
                        closeTimer.Stop();
                        RenderTargetBitmap rtb = new RenderTargetBitmap(
                            (int)(w.ActualWidth * 1.5),
                            (int)(w.ActualHeight * 1.5),
                            144, 144, PixelFormats.Pbgra32);
                        rtb.Render(w);
                        PngBitmapEncoder enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        string outArg = args.FirstOrDefault(a => a.StartsWith("--out="));
                        string shot = outArg != null ? outArg.Substring(6) : Path.Combine(exeDir, "ui-live.png");
                        using (FileStream fs = File.Create(shot)) { enc.Save(fs); }
                        w.Close();
                    };
                    closeTimer.Start();
                };
                testApp.Run(w);
                return 0;
            }

            Application app = new Application();
            MainWindow win = new MainWindow(exeDir);
            app.Run(win);
            return 0;
        }
    }
}
