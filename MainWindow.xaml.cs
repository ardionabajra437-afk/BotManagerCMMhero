using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Microsoft.Win32;

using GdiBitmap = System.Drawing.Bitmap;
using GdiGraphics = System.Drawing.Graphics;
using GdiRectangle = System.Drawing.Rectangle;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GdiImageLockMode = System.Drawing.Imaging.ImageLockMode;
using System.Reflection;
using CvMat = OpenCvSharp.Mat;
using CvSize = OpenCvSharp.Size;
using CvRect = OpenCvSharp.Rect;
using Cv2 = OpenCvSharp.Cv2;
using CvImreadModes = OpenCvSharp.ImreadModes;
using CvTemplateMatchModes = OpenCvSharp.TemplateMatchModes;
using CvColorConversionCodes = OpenCvSharp.ColorConversionCodes;
using OpenCvSharp.Extensions;

namespace CSharpAppLauncher
{
    public partial class MainWindow : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetCursorPos(out POINT lpPoint);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        static extern IntPtr BeginDeferWindowPos(int nNumWindows);

        [DllImport("user32.dll")]
        static extern IntPtr DeferWindowPos(IntPtr hWinPosInfo, IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        static extern bool EndDeferWindowPos(IntPtr hWinPosInfo);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        static extern void mouse_event(uint f, uint dx, uint dy, uint d, int ei);

        [DllImport("user32.dll")]
        static extern bool SetCursorPos(int x, int y);

        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_SHOWWINDOW = 0x0040;

        private readonly List<BotEntry> botEntries = new();
        private bool isRunning = false;
        private bool isPaused = false;
        private CancellationTokenSource? cts;
        private BotLauncher? launcher;
        private string nsPatchFilePath = "";
        private string currentConfigPath = "";
        private bool isAutoArrangeOn = false;
        private Storyboard? shurikenStoryboard;

        private readonly DispatcherTimer clockTimer = new();
        private readonly DispatcherTimer uptimeTimer = new();
        private readonly DispatcherTimer fdTimer = new();
        private int uptimeSeconds = 0;

        private static readonly SolidColorBrush ClrGreen = new(Color.FromRgb(0, 255, 157));
        private static readonly SolidColorBrush ClrRed = new(Color.FromRgb(255, 77, 109));
        private static readonly SolidColorBrush ClrAmber = new(Color.FromRgb(255, 209, 102));
        private static readonly SolidColorBrush ClrCyan = new(Color.FromRgb(0, 229, 255));
        private static readonly SolidColorBrush ClrMuted = new(Color.FromRgb(90, 106, 138));
        private static readonly SolidColorBrush ClrDim = new(Color.FromRgb(46, 63, 96));
        private static readonly SolidColorBrush ClrText = new(Color.FromRgb(232, 240, 255));

        public static readonly string[] CastleNames = { "Hiroshima", "Himeji", "Okazaki", "Kumamoto", "Inuyama", "Hikone", "Gifu" };
        public static readonly string[] AllCmmMissions = {
            "Gacha", "Dragon Hunt", "Shadow War", "Yuki Onna Battle", "Yuki Onna Minigame",
            "Anniversary Battle", "Anniversary Minigame", "Sakura Bloom Battle", "Daily Claims",
            "Moyai", "Daily TP", "SS Training", "Eudemon Garden", "Friendship Battle",
            "Monster Hunter", "Hunting House", "Crew Minigame", "Anniversary Special Battle", "Crew",
            "Clan War", "Bleed Check", "Leveling", "Grade S", "Chunin", "Jounin", "Special Jounin", "Ninja Tutor"
        };

        public MainWindow()
        {
            InitializeComponent();
            LoadCastleList();
            StartClock();
            InitializeShurikenAnimation();

            for (int i = 0; i < 3; i++) AddBotRow();
            UpdateBotCount();
            UpdateBurnVisibility();
            UpdateCastleVisibility();
            UpdateLoopVisibility();

            rbFDCrew.Checked += Mode_Changed;
            rbDaily.Checked += Mode_Changed;
            UpdateModeUI();

            Log("ℹ CMMhero Auto-Bot siap digunakan! 🔥");
        }

        private void Mode_Changed(object sender, RoutedEventArgs e) { UpdateModeUI(); }

        private void UpdateModeUI()
        {
            bool isFD = rbFDCrew != null && rbFDCrew.IsChecked == true;

            if (panelGlobalCastleBurn != null) panelGlobalCastleBurn.Visibility = isFD ? Visibility.Visible : Visibility.Collapsed;
            if (chkPerBotCastle != null) chkPerBotCastle.Visibility = isFD ? Visibility.Visible : Visibility.Collapsed;
            if (chkPerBotBurn != null) chkPerBotBurn.Visibility = isFD ? Visibility.Visible : Visibility.Collapsed;
            if (btnRefreshFD != null) btnRefreshFD.Visibility = isFD ? Visibility.Visible : Visibility.Collapsed;

            UpdateFDVisibility(isFD);
            UpdateCharVisibility(isFD);

            if (!isFD)
            {
                if (chkPerBotCastle != null && chkPerBotCastle.IsChecked == true) chkPerBotCastle.IsChecked = false;
                if (chkPerBotBurn != null && chkPerBotBurn.IsChecked == true) chkPerBotBurn.IsChecked = false;
            }

            if (rbFDCrew != null && rbDaily != null)
            {
                if (isFD) Log("🌍 Mode FD Crew: AKTIF — Pengaturan Castle & FD diaktifkan.");
                else Log("🌍 Mode Daily: AKTIF — Launcher hanya membuka bot (Auto-start OFF).");
            }
        }

        private void UpdateFDVisibility(bool show)
        {
            if (hdrFD != null) hdrFD.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (hdrColGapFD1 != null) hdrColGapFD1.Width = show ? new GridLength(4) : new GridLength(0);
            if (hdrColFD != null) hdrColFD.Width = show ? new GridLength(24) : new GridLength(0);
            if (hdrColGapFD2 != null) hdrColGapFD2.Width = show ? new GridLength(4) : new GridLength(0);

            foreach (var entry in botEntries)
            {
                if (entry == null) continue;
                if (entry.FDIcon != null) entry.FDIcon.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (entry.ColGapFd1 != null) entry.ColGapFd1.Width = show ? new GridLength(4) : new GridLength(0);
                if (entry.ColFd != null) entry.ColFd.Width = show ? new GridLength(24) : new GridLength(0);
                if (entry.ColGapFd2 != null) entry.ColGapFd2.Width = show ? new GridLength(4) : new GridLength(0);
            }
        }

        private void UpdateCharVisibility(bool show)
        {
            if (hdrChar != null) hdrChar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (hdrColGapChar1 != null) hdrColGapChar1.Width = show ? new GridLength(4) : new GridLength(0);
            if (hdrColChar != null) hdrColChar.Width = show ? new GridLength(40) : new GridLength(0);

            foreach (var entry in botEntries)
            {
                if (entry == null) continue;
                if (entry.CharCombo != null) entry.CharCombo.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (entry.ColGapChar != null) entry.ColGapChar.Width = show ? new GridLength(4) : new GridLength(0);
                if (entry.ColChar != null) entry.ColChar.Width = show ? new GridLength(40) : new GridLength(0);
            }
        }

        // ======================================================================
        // WINDOW CHROME & ANIMASI SETTINGS (SLIDE IN/OUT)
        // ======================================================================
        private void BtnOpenSettings_Click(object sender, RoutedEventArgs e)
        {
            if (pnlSettingsSide != null)
            {
                if (pnlSettingsSide.Visibility == Visibility.Collapsed)
                {
                    // 1. Kunci lebar Kolom 0 agar tidak ikut mengecil saat window nge-expand
                    if (RootGrid != null && RootGrid.ColumnDefinitions.Count > 0)
                    {
                        double currentMainWidth = RootGrid.ColumnDefinitions[0].ActualWidth;
                        RootGrid.ColumnDefinitions[0].Width = new GridLength(currentMainWidth);
                    }

                    // 2. Tampilkan Header & Panel
                    if (pnlSettingsHeader != null) pnlSettingsHeader.Visibility = Visibility.Visible;
                    pnlSettingsSide.Visibility = Visibility.Visible;

                    // 3. Lebarkan window
                    if (this.WindowState == WindowState.Normal)
                    {
                        this.Width += 360;
                    }

                    // 4. MAINKAN ANIMASI SLIDE IN
                    var slideIn = new DoubleAnimation
                    {
                        From = 360,
                        To = 0,
                        Duration = TimeSpan.FromSeconds(0.3),
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                    };

                    var fadeIn = new DoubleAnimation
                    {
                        From = 0,
                        To = 1,
                        Duration = TimeSpan.FromSeconds(0.2)
                    };

                    pnlSettingsSide.RenderTransform = new TranslateTransform(360, 0);
                    pnlSettingsSide.RenderTransform.BeginAnimation(TranslateTransform.XProperty, slideIn);
                    pnlSettingsSide.BeginAnimation(Border.OpacityProperty, fadeIn);
                }
                else
                {
                    BtnCloseSettings_Click(sender, e);
                }
            }
        }

        private void BtnCloseSettings_Click(object sender, RoutedEventArgs e)
        {
            if (pnlSettingsSide != null && pnlSettingsSide.Visibility == Visibility.Visible)
            {
                // 1. MAINKAN ANIMASI SLIDE OUT
                var slideOut = new DoubleAnimation
                {
                    From = 0,
                    To = 360,
                    Duration = TimeSpan.FromSeconds(0.25),
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
                };

                var fadeOut = new DoubleAnimation
                {
                    From = 1,
                    To = 0,
                    Duration = TimeSpan.FromSeconds(0.2)
                };

                // Saat animasi selesai, sembunyikan panel & kembalikan ukuran window
                slideOut.Completed += (s, ev) =>
                {
                    pnlSettingsSide.Visibility = Visibility.Collapsed;
                    if (pnlSettingsHeader != null) pnlSettingsHeader.Visibility = Visibility.Collapsed;

                    if (this.WindowState == WindowState.Normal)
                    {
                        this.Width -= 360;
                    }

                    if (RootGrid != null && RootGrid.ColumnDefinitions.Count > 0)
                    {
                        RootGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                    }
                };

                pnlSettingsSide.RenderTransform.BeginAnimation(TranslateTransform.XProperty, slideOut);
                pnlSettingsSide.BeginAnimation(Border.OpacityProperty, fadeOut);
            }
        }

        private void TabGlobal_Checked(object sender, RoutedEventArgs e) { if (gridTabGlobal != null) gridTabGlobal.Visibility = Visibility.Visible; if (gridTabAdvanced != null) gridTabAdvanced.Visibility = Visibility.Collapsed; }
        private void TabAdvanced_Checked(object sender, RoutedEventArgs e) { if (gridTabGlobal != null) gridTabGlobal.Visibility = Visibility.Collapsed; if (gridTabAdvanced != null) gridTabAdvanced.Visibility = Visibility.Visible; }
        private void NumericTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter) { System.Windows.Input.Keyboard.ClearFocus(); this.Focus(); e.Handled = true; } }

        private void InitializeShurikenAnimation()
        {
            var anim = new DoubleAnimation { From = 0, To = 360, Duration = TimeSpan.FromSeconds(1.5), RepeatBehavior = RepeatBehavior.Forever };
            Storyboard.SetTarget(anim, iconShuriken);
            Storyboard.SetTargetProperty(anim, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
            shurikenStoryboard = new Storyboard(); shurikenStoryboard.Children.Add(anim);
        }

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { if (e.ClickCount == 2) BtnMaximize_Click(sender, e); else DragMove(); }
        private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void BtnMaximize_Click(object sender, RoutedEventArgs e) { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; btnMax.Content = WindowState == WindowState.Maximized ? "❐" : "☐"; }
        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private void LoadCastleList() { if (cmbCastle == null) return; foreach (var c in CastleNames) cmbCastle.Items.Add(c); cmbCastle.SelectedIndex = 0; }
        private void StartClock() { clockTimer.Interval = TimeSpan.FromSeconds(1); clockTimer.Tick += (s, e) => { if (lblClock != null) lblClock.Text = DateTime.Now.ToString("HH:mm:ss"); }; clockTimer.Start(); }
        private void StartUptime() { uptimeSeconds = 0; if (runUptime != null) runUptime.Text = "00:00:00"; uptimeTimer.Interval = TimeSpan.FromSeconds(1); uptimeTimer.Tick += (s, e) => { uptimeSeconds++; if (runUptime != null) runUptime.Text = $"{uptimeSeconds / 3600:D2}:{(uptimeSeconds % 3600) / 60:D2}:{uptimeSeconds % 60:D2}"; }; uptimeTimer.Start(); }
        private void StopUptime() { uptimeTimer.Stop(); if (runUptime != null) runUptime.Text = "00:00:00"; }
        private void SetProgressWidth(double fraction) { try { if (progressBar == null || progressBar.Parent is not Border parent) return; double maxW = parent.ActualWidth > 4 ? parent.ActualWidth : 0; var anim = new DoubleAnimation(progressBar.Width, maxW * fraction, TimeSpan.FromMilliseconds(600)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }; progressBar.BeginAnimation(WidthProperty, anim); } catch { } }
        private void UpdateBotCount() { try { if (runBotCount == null) return; int total = botEntries.Count; int running = botEntries.Count(b => b != null && b.IsRunning); runBotCount.Text = $"{running} / {total}"; } catch { } }

        private void SetStatusRunning() { isRunning = true; Dispatcher.Invoke(() => { try { if (lblStatus != null) { lblStatus.Text = "RUNNING"; lblStatus.Foreground = ClrCyan; } if (statusPill != null) { statusPill.Background = new SolidColorBrush(Color.FromRgb(0, 20, 30)); statusPill.BorderBrush = new SolidColorBrush(Color.FromRgb(0, 60, 80)); } if (lblStatusDetail != null) { lblStatusDetail.Text = "Bot berjalan..."; lblStatusDetail.Foreground = ClrText; } if (dotStatus != null) dotStatus.Visibility = Visibility.Collapsed; if (iconShuriken != null) iconShuriken.Visibility = Visibility.Visible; shurikenStoryboard?.Begin(); } catch { } }); Log("▶ Status: Running"); }
        private void SetStatusIdle() { isRunning = false; Dispatcher.Invoke(() => { try { if (lblStatus != null) { lblStatus.Text = "IDLE"; lblStatus.Foreground = ClrGreen; } if (statusPill != null) { statusPill.Background = new SolidColorBrush(Color.FromRgb(0, 26, 13)); statusPill.BorderBrush = new SolidColorBrush(Color.FromRgb(0, 96, 61)); } if (lblStatusDetail != null) { lblStatusDetail.Text = "Idle — Menunggu perintah"; lblStatusDetail.Foreground = ClrText; } shurikenStoryboard?.Stop(); if (iconShuriken != null) iconShuriken.Visibility = Visibility.Collapsed; if (dotStatus != null) dotStatus.Visibility = Visibility.Visible; foreach (var en in botEntries) { if (en != null) { en.IsRunning = false; SetBotDot(en, false); } } UpdateBotCount(); SetProgressWidth(0); StopUptime(); StopFDPolling(); } catch { } }); Log("⏹ Status: Idle"); }

        private void AddBotRow(string? presetCastle = null, string? presetUser = null, string? presetPass = null, int presetChar = 1, string presetBurn = "1", string presetLoop = "5")
        {
            var entry = new BotEntry(); var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };

            for (int i = 0; i < 23; i++) { double w = 4; if (i % 2 == 0) { if (i == 0) w = 24; else if (i == 2) w = 1; else if (i == 4) w = 85; else if (i == 6) w = 80; else if (i == 8) w = 40; else if (i == 10) w = 45; else if (i == 12) w = 85; else if (i == 14) w = 45; else if (i == 16) w = 24; else if (i == 18) w = 12; else if (i == 20) w = 50; else if (i == 22) w = 24; } var colDef = new ColumnDefinition { Width = (i == 2) ? new GridLength(1, GridUnitType.Star) : new GridLength(w) }; if (i == 7) entry.ColGapChar = colDef; if (i == 8) entry.ColChar = colDef; if (i == 9) entry.ColGapBurn = colDef; if (i == 10) entry.ColBurn = colDef; if (i == 11) entry.ColGapCastle = colDef; if (i == 12) entry.ColCastle = colDef; if (i == 13) entry.ColGapLoop = colDef; if (i == 14) entry.ColLoop = colDef; if (i == 15) entry.ColGapFd1 = colDef; if (i == 16) entry.ColFd = colDef; if (i == 17) entry.ColGapFd2 = colDef; row.ColumnDefinitions.Add(colDef); }

            int idx = botEntries.Count + 1; var badge = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(40, 0, 229, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(80, 0, 229, 255)), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = idx.ToString(), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = ClrCyan, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }; Grid.SetColumn(badge, 0);

            var txtPath = new TextBox { Style = (Style)FindResource("GlassTextBox"), FontFamily = new FontFamily("Consolas"), FontSize = 10, Foreground = ClrMuted }; Grid.SetColumn(txtPath, 2);

            bool showCreds = chkShowCredentials != null && chkShowCredentials.IsChecked == true;

            var gridUser = new Grid(); var txtUserPlain = new TextBox { Style = (Style)FindResource("GlassTextBox"), ToolTip = "Username", Visibility = showCreds ? Visibility.Visible : Visibility.Collapsed }; var txtUserHidden = new PasswordBox { Style = (Style)FindResource("GlassPasswordBox"), ToolTip = "Username", Visibility = showCreds ? Visibility.Collapsed : Visibility.Visible }; txtUserPlain.KeyDown += NumericTextBox_KeyDown; bool isSyncUser = false; txtUserPlain.TextChanged += (s, e) => { if (!isSyncUser) { isSyncUser = true; txtUserHidden.Password = txtUserPlain.Text; isSyncUser = false; } }; txtUserHidden.PasswordChanged += (s, e) => { if (!isSyncUser) { isSyncUser = true; txtUserPlain.Text = txtUserHidden.Password; isSyncUser = false; } }; gridUser.Children.Add(txtUserPlain); gridUser.Children.Add(txtUserHidden); Grid.SetColumn(gridUser, 4);

            var gridPass = new Grid(); var txtPassPlain = new TextBox { Style = (Style)FindResource("GlassTextBox"), ToolTip = "Password", Visibility = showCreds ? Visibility.Visible : Visibility.Collapsed }; var txtPassHidden = new PasswordBox { Style = (Style)FindResource("GlassPasswordBox"), ToolTip = "Password", Visibility = showCreds ? Visibility.Collapsed : Visibility.Visible }; txtPassPlain.KeyDown += NumericTextBox_KeyDown; bool isSyncPass = false; txtPassPlain.TextChanged += (s, e) => { if (!isSyncPass) { isSyncPass = true; txtPassHidden.Password = txtPassPlain.Text; isSyncPass = false; } }; txtPassHidden.PasswordChanged += (s, e) => { if (!isSyncPass) { isSyncPass = true; txtPassPlain.Text = txtPassHidden.Password; isSyncPass = false; } }; gridPass.Children.Add(txtPassPlain); gridPass.Children.Add(txtPassHidden); Grid.SetColumn(gridPass, 6);

            entry.UserPlain = txtUserPlain; entry.UserHidden = txtUserHidden; entry.PassPlain = txtPassPlain; entry.PassHidden = txtPassHidden; entry.Username = presetUser ?? ""; entry.Password = presetPass ?? "";

            bool isFDMode = rbFDCrew != null && rbFDCrew.IsChecked == true;
            var cmbChar = new ComboBox { Style = (Style)FindResource("GlassComboBox"), ToolTip = "Slot", Visibility = isFDMode ? Visibility.Visible : Visibility.Collapsed }; for (int c = 1; c <= 6; c++) cmbChar.Items.Add(c.ToString()); cmbChar.SelectedIndex = Math.Clamp(presetChar - 1, 0, 5); Grid.SetColumn(cmbChar, 8);

            bool perBotBurn = chkPerBotBurn != null && chkPerBotBurn.IsChecked == true; var txtBurn = new TextBox { Style = (Style)FindResource("GlassTextBox"), Text = presetBurn ?? "1", ToolTip = "Burn", HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 22, MaxLength = 4, Visibility = perBotBurn ? Visibility.Visible : Visibility.Collapsed, Padding = new Thickness(2, 0, 2, 0) }; txtBurn.KeyDown += NumericTextBox_KeyDown; Grid.SetColumn(txtBurn, 10);

            bool perBotCastle = chkPerBotCastle != null && chkPerBotCastle.IsChecked == true; var cmbBotCastle = new ComboBox { Style = (Style)FindResource("GlassComboBox"), Visibility = perBotCastle ? Visibility.Visible : Visibility.Collapsed, ToolTip = "Castle" }; foreach (var c in CastleNames) cmbBotCastle.Items.Add(c); int castleIdx = string.IsNullOrEmpty(presetCastle) ? (cmbCastle?.SelectedIndex ?? 0) : Array.IndexOf(CastleNames, presetCastle); cmbBotCastle.SelectedIndex = Math.Max(0, castleIdx); Grid.SetColumn(cmbBotCastle, 12);

            bool loopOn = chkLoopMissions != null && chkLoopMissions.IsChecked == true; var txtLoop = new TextBox { Style = (Style)FindResource("GlassTextBox"), Text = string.IsNullOrEmpty(presetLoop) ? "5" : presetLoop, ToolTip = "Loop Every (menit)", HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 22, MaxLength = 4, Visibility = loopOn ? Visibility.Visible : Visibility.Collapsed, Padding = new Thickness(2, 0, 2, 0) }; txtLoop.KeyDown += NumericTextBox_KeyDown; Grid.SetColumn(txtLoop, 14);

            var txtFD = new TextBlock { Text = "—", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = ClrDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Status FD Crew", Visibility = isFDMode ? Visibility.Visible : Visibility.Collapsed }; Grid.SetColumn(txtFD, 16);

            var dot = new Ellipse { Width = 6, Height = 6, Fill = ClrDim, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; Grid.SetColumn(dot, 18);

            var btnBrowse = MakeGhostBtn("Pilih", ClrMuted); btnBrowse.Click += (s, ev) => { var ofd = new OpenFileDialog { Filter = "Executable|*.exe|All files|*.*" }; if (ofd.ShowDialog() == true) txtPath.Text = ofd.FileName; }; Grid.SetColumn(btnBrowse, 20);

            var btnRemove = MakeGhostBtn("✕", ClrRed); btnRemove.Click += (s, ev) => { botEntries.Remove(entry); pnlBotList?.Children.Remove(row); RenumberRows(); UpdateBotCount(); }; Grid.SetColumn(btnRemove, 22);

            row.Children.Add(badge); row.Children.Add(txtPath); row.Children.Add(gridUser); row.Children.Add(gridPass); row.Children.Add(cmbChar); row.Children.Add(txtBurn); row.Children.Add(cmbBotCastle); row.Children.Add(txtLoop); row.Children.Add(txtFD); row.Children.Add(dot); row.Children.Add(btnBrowse); row.Children.Add(btnRemove); if (pnlBotList != null) pnlBotList.Children.Add(row);

            entry.PathTextBox = txtPath; entry.CharCombo = cmbChar; entry.BurnTextBox = txtBurn; entry.CastleCombo = cmbBotCastle; entry.LoopTextBox = txtLoop; entry.FDIcon = txtFD; entry.StatusDot = dot; entry.NumBorder = badge; botEntries.Add(entry);

            if (!isFDMode) { if (entry.ColGapChar != null) entry.ColGapChar.Width = new GridLength(0); if (entry.ColChar != null) entry.ColChar.Width = new GridLength(0); }
            if (!perBotBurn) { if (entry.ColGapBurn != null) entry.ColGapBurn.Width = new GridLength(0); if (entry.ColBurn != null) entry.ColBurn.Width = new GridLength(0); }
            if (!perBotCastle) { if (entry.ColGapCastle != null) entry.ColGapCastle.Width = new GridLength(0); if (entry.ColCastle != null) entry.ColCastle.Width = new GridLength(0); }
            if (!loopOn) { if (entry.ColGapLoop != null) entry.ColGapLoop.Width = new GridLength(0); if (entry.ColLoop != null) entry.ColLoop.Width = new GridLength(0); }
            if (!isFDMode) { if (entry.ColGapFd1 != null) entry.ColGapFd1.Width = new GridLength(0); if (entry.ColFd != null) entry.ColFd.Width = new GridLength(0); if (entry.ColGapFd2 != null) entry.ColGapFd2.Width = new GridLength(0); }

            if (svBotList != null) svBotList.ScrollToBottom();
        }

        private void RenumberRows() { for (int i = 0; i < botEntries.Count; i++) if (botEntries[i].NumBorder?.Child is TextBlock tb) tb.Text = (i + 1).ToString(); }
        private void SetBotDot(BotEntry entry, bool running) { if (entry != null && entry.StatusDot != null) entry.StatusDot.Fill = running ? ClrGreen : ClrDim; }

        private static Button MakeGhostBtn(string text, SolidColorBrush color) { var btn = new Button { Content = text, Height = 22, FontSize = 9, Background = new SolidColorBrush(Color.FromArgb(30, color.Color.R, color.Color.G, color.Color.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(80, color.Color.R, color.Color.G, color.Color.B)), BorderThickness = new Thickness(1), Foreground = color, Cursor = System.Windows.Input.Cursors.Hand, Padding = new Thickness(0) }; var tpl = new ControlTemplate(typeof(Button)); var bd = new FrameworkElementFactory(typeof(Border)); bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4)); bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) }); bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) }); bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) }); var cp = new FrameworkElementFactory(typeof(ContentPresenter)); cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center); cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center); bd.AppendChild(cp); tpl.VisualTree = bd; btn.Template = tpl; return btn; }

        private void Log(string? message)
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => Log(message)); return; }
            try
            {
                if (rtbLog == null) return; if (rtbLog.Document == null) rtbLog.Document = new FlowDocument();
                string safeMsg = message ?? ""; var now = DateTime.Now.ToString("HH:mm:ss"); var para = new Paragraph { Margin = new Thickness(0), LineHeight = 16 }; para.Inlines.Add(new Run($"[{now}] ") { Foreground = ClrDim });
                SolidColorBrush msgColor = safeMsg.StartsWith("✓") || safeMsg.Contains("✅") || safeMsg.Contains("🔄") ? ClrGreen : safeMsg.StartsWith("✗") || safeMsg.Contains("❌") || safeMsg.Contains("Gagal") ? ClrRed : safeMsg.StartsWith("⚠") ? ClrAmber : safeMsg.StartsWith("ℹ") || safeMsg.StartsWith("🛡️") || safeMsg.StartsWith("🌍") || safeMsg.StartsWith("🔲") || safeMsg.StartsWith("👁") ? ClrCyan : ClrMuted;
                para.Inlines.Add(new Run(safeMsg) { Foreground = msgColor }); rtbLog.Document.Blocks.Add(para); rtbLog.ScrollToEnd();
            }
            catch { }
        }

        private void BtnAddBot_Click(object sender, RoutedEventArgs e) { AddBotRow(); UpdateBotCount(); }
        private void BtnClearAll_Click(object sender, RoutedEventArgs e) { if (botEntries.Count == 0) return; int count = botEntries.Count; botEntries.Clear(); if (pnlBotList != null) pnlBotList.Children.Clear(); UpdateBotCount(); Log($"🗑 {count} bot dihapus."); }

        private void BtnImportAccounts_Click(object sender, RoutedEventArgs e)
        {
            try { var ofd = new OpenFileDialog { Title = "Pilih file Accounts (.txt)", Filter = "Text files|*.txt|All files|*.*" }; if (ofd.ShowDialog() == true) { string[] lines = File.ReadAllLines(ofd.FileName).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray(); int appliedCount = 0; int currentRow = 0; for (int i = 0; i < lines.Length; i += 2) { string user = lines[i].Trim(); string pass = (i + 1 < lines.Length) ? lines[i + 1].Trim() : ""; if (currentRow >= botEntries.Count) AddBotRow(); var entry = botEntries[currentRow]; if (entry != null) { entry.Username = user; entry.Password = pass; } appliedCount++; currentRow++; } UpdateBotCount(); Log($"✓ {appliedCount} akun diimpor."); } } catch (Exception ex) { Log($"✗ Gagal import: {ex.Message}"); }
        }

        private void ChkShowCredentials_Changed(object sender, RoutedEventArgs e)
        {
            bool show = chkShowCredentials != null && chkShowCredentials.IsChecked == true;
            foreach (var entry in botEntries) { if (entry == null) continue; if (entry.UserPlain != null) entry.UserPlain.Visibility = show ? Visibility.Visible : Visibility.Collapsed; if (entry.UserHidden != null) entry.UserHidden.Visibility = show ? Visibility.Collapsed : Visibility.Visible; if (entry.PassPlain != null) entry.PassPlain.Visibility = show ? Visibility.Visible : Visibility.Collapsed; if (entry.PassHidden != null) entry.PassHidden.Visibility = show ? Visibility.Collapsed : Visibility.Visible; }
            if (sender != null) Log(show ? "👁 Mode Privasi: OFF." : "👁 Mode Privasi: ON.");
        }

        private void UpdateCastleVisibility() { if (hdrCastle == null) return; bool on = chkPerBotCastle != null && chkPerBotCastle.IsChecked == true; hdrCastle.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (hdrColGapCastle != null) hdrColGapCastle.Width = on ? new GridLength(4) : new GridLength(0); if (hdrColCastle != null) hdrColCastle.Width = on ? new GridLength(85) : new GridLength(0); foreach (var entry in botEntries) { if (entry == null) continue; if (entry.CastleCombo != null) entry.CastleCombo.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (entry.ColGapCastle != null) entry.ColGapCastle.Width = on ? new GridLength(4) : new GridLength(0); if (entry.ColCastle != null) entry.ColCastle.Width = on ? new GridLength(85) : new GridLength(0); } }
        private void UpdateBurnVisibility() { if (hdrBurn == null) return; bool on = chkPerBotBurn != null && chkPerBotBurn.IsChecked == true; hdrBurn.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (hdrColGapBurn != null) hdrColGapBurn.Width = on ? new GridLength(4) : new GridLength(0); if (hdrColBurn != null) hdrColBurn.Width = on ? new GridLength(45) : new GridLength(0); foreach (var entry in botEntries) { if (entry == null) continue; if (entry.BurnTextBox != null) entry.BurnTextBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (entry.ColGapBurn != null) entry.ColGapBurn.Width = on ? new GridLength(4) : new GridLength(0); if (entry.ColBurn != null) entry.ColBurn.Width = on ? new GridLength(45) : new GridLength(0); } }
        private void UpdateLoopVisibility() { if (hdrLoop == null) return; bool on = chkLoopMissions != null && chkLoopMissions.IsChecked == true; hdrLoop.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (hdrColGapLoop != null) hdrColGapLoop.Width = on ? new GridLength(4) : new GridLength(0); if (hdrColLoop != null) hdrColLoop.Width = on ? new GridLength(45) : new GridLength(0); foreach (var entry in botEntries) { if (entry == null) continue; if (entry.LoopTextBox != null) entry.LoopTextBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (entry.ColGapLoop != null) entry.ColGapLoop.Width = on ? new GridLength(4) : new GridLength(0); if (entry.ColLoop != null) entry.ColLoop.Width = on ? new GridLength(45) : new GridLength(0); } }

        private void ChkPerBotCastle_Changed(object sender, RoutedEventArgs e) { UpdateCastleVisibility(); bool on = chkPerBotCastle != null && chkPerBotCastle.IsChecked == true; if (sender != null) Log(on ? "🌍 Castle Per-Bot: AKTIF." : "🌍 Castle Global: AKTIF."); }
        private void ChkPerBotBurn_Changed(object sender, RoutedEventArgs e) { UpdateBurnVisibility(); bool on = chkPerBotBurn != null && chkPerBotBurn.IsChecked == true; if (sender != null) Log(on ? "🌍 Burn Per-Bot: AKTIF." : "🌍 Burn Global: AKTIF."); }
        private void ChkLoopMissions_Changed(object sender, RoutedEventArgs e) { UpdateLoopVisibility(); bool on = chkLoopMissions != null && chkLoopMissions.IsChecked == true; if (sender != null) Log(on ? "🔁 Loop Missions: AKTIF — isi nilai LOOP per-bot (menit)." : "🔁 Loop Missions: NONAKTIF."); }
        private void ChkNsPatch_Changed(object sender, RoutedEventArgs e) { bool on = chkNsPatch != null && chkNsPatch.IsChecked == true; Log(on ? "ℹ NS Patch aktif." : "ℹ NS Patch nonaktif."); if (!on && lblNsPatchPath != null) { lblNsPatchPath.Text = "— Kosong —"; lblNsPatchPath.Foreground = new SolidColorBrush(Color.FromRgb(58, 74, 106)); nsPatchFilePath = ""; } }

        private void BtnBrowseNsPatch_Click(object sender, RoutedEventArgs e) { if (chkNsPatch != null && chkNsPatch.IsChecked != true) chkNsPatch.IsChecked = true; var ofd = new OpenFileDialog { Title = "Pilih NS Patch", Filter = "Semua file|*.*" }; if (ofd.ShowDialog() == true) { nsPatchFilePath = ofd.FileName; if (lblNsPatchPath != null) { lblNsPatchPath.Text = Path.GetFileName(nsPatchFilePath); lblNsPatchPath.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)); } Log($"✓ NS Patch dipilih: {Path.GetFileName(nsPatchFilePath)}"); } }

        private void BtnApplyNsPatch_Click(object sender, RoutedEventArgs e)
        {
            try { if (chkNsPatch != null && chkNsPatch.IsChecked != true) { Log("⚠ Aktifkan checklist NS Patch dulu."); return; } if (string.IsNullOrEmpty(nsPatchFilePath) || !File.Exists(nsPatchFilePath)) { Log("⚠ Pilih NS Patch valid dulu."); return; } int applied = 0, failed = 0; foreach (var entry in botEntries) { if (entry == null) continue; string exePath = entry.PathTextBox?.Text?.Trim() ?? ""; if (string.IsNullOrEmpty(exePath)) continue; string botDir = Path.GetDirectoryName(exePath) ?? ""; if (string.IsNullOrEmpty(botDir)) continue; try { string settingsPath = Path.Combine(botDir, "settings.json"); JObject cfg = new JObject(); if (File.Exists(settingsPath)) { try { cfg = JObject.Parse(File.ReadAllText(settingsPath)); } catch { } } cfg["GamePath"] = nsPatchFilePath; File.WriteAllText(settingsPath, cfg.ToString(Formatting.Indented)); applied++; } catch { failed++; } } Log(failed > 0 ? $"⚠ Patch ke {applied} bot, {failed} gagal." : $"✓ Patch berhasil ke {applied} bot."); } catch (Exception ex) { Log($"✗ Error Apply NS Patch: {ex.Message}"); }
        }

        private void BtnAutoSearch_Click(object sender, RoutedEventArgs e)
        {
            try { using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Pilih folder CREW", ShowNewFolderButton = false }; if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return; string rootFolder = dialog.SelectedPath; string keyword = txtWindowKeyword?.Text?.Trim() ?? "CMMhero"; if (string.IsNullOrEmpty(keyword)) keyword = "CMMhero"; var found = new List<string>(); try { foreach (var exePath in Directory.EnumerateFiles(rootFolder, "*.exe", SearchOption.AllDirectories)) if (Path.GetFileNameWithoutExtension(exePath).IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) found.Add(exePath); } catch (Exception ex) { Log($"✗ Gagal scan folder: {ex.Message}"); return; } if (found.Count == 0) { Log($"⚠ Tidak ada *{keyword}*.exe di: {rootFolder}"); return; } found.Sort((a, b) => { static int FolderNum(string p) { var dir = Path.GetFileName(Path.GetDirectoryName(p) ?? "") ?? ""; return int.TryParse(dir, out int n) ? n : int.MaxValue; } return FolderNum(a).CompareTo(FolderNum(b)); }); int added = 0; foreach (var path in found) { if (botEntries.Any(b => b != null && (b.PathTextBox?.Text ?? "").Equals(path, StringComparison.OrdinalIgnoreCase))) continue; string presetUser = ""; string presetPass = ""; try { string dir = Path.GetDirectoryName(path) ?? ""; if (!string.IsNullOrEmpty(dir)) { string jsonPath = Path.Combine(dir, "settings.json"); if (File.Exists(jsonPath)) { var cfg = JObject.Parse(File.ReadAllText(jsonPath)); presetUser = cfg["UsernameInput"]?.ToString() ?? ""; presetPass = cfg["PasswordInput"]?.ToString() ?? ""; } } } catch { } AddBotRow(presetUser: presetUser, presetPass: presetPass); if (botEntries.Last().PathTextBox != null) botEntries.Last().PathTextBox!.Text = path; added++; } UpdateBotCount(); Log($"✓ Auto Search: {added} bot ditambahkan (User/Pass diload otomatis)."); } catch (Exception ex) { Log($"✗ Error Auto Search: {ex.Message}"); }
        }

        private void BtnCopyLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (rtbLog != null && rtbLog.Document != null)
                {
                    var text = new TextRange(rtbLog.Document.ContentStart, rtbLog.Document.ContentEnd).Text;
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        Clipboard.SetText(text);
                        Log("✓ Log di-copy.");
                    }
                }
            }
            catch { }
        }

        // TAMBAHKAN INI:
        private void BtnClearLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (rtbLog != null && rtbLog.Document != null)
                {
                    rtbLog.Document.Blocks.Clear();
                    Log("ℹ Log dibersihkan.");
                }
            }
            catch { }
        }

        private void SaveToFile(string path) { try { var config = new AppConfig { IsFDCrewMode = rbFDCrew?.IsChecked == true, PerBotCastle = chkPerBotCastle?.IsChecked == true, PerBotBurn = chkPerBotBurn?.IsChecked == true, SelectedCastle = cmbCastle?.SelectedItem?.ToString(), GlobalBurn = txtGlobalBurn?.Text?.Trim() ?? "1", WindowKeyword = txtWindowKeyword?.Text?.Trim() ?? "CMMhero", PollInterval = txtPollInterval?.Text ?? "2", ClickTimeout = txtClickTimeout?.Text ?? "120", StuckTimeout = txtStuckTimeout?.Text ?? "300", WatchdogTimeout = txtWatchdogTimeout?.Text ?? "180", NsPatchEnabled = chkNsPatch?.IsChecked == true, NsPatchFile = nsPatchFilePath, LoopMissionsEnabled = chkLoopMissions?.IsChecked == true, Bots = botEntries.Where(b => b != null).Select(b => new BotConfig { Path = b.PathTextBox?.Text ?? "", Username = b.Username, Password = b.Password, CharSlot = (b.CharCombo?.SelectedItem as string) ?? "1", Activity = "Crew", Burn = b.BurnTextBox?.Text ?? "1", BotCastle = b.CastleCombo?.SelectedItem?.ToString() ?? "", LoopEvery = string.IsNullOrEmpty(b.LoopTextBox?.Text) ? "5" : b.LoopTextBox!.Text, }).ToList() }; File.WriteAllText(path, JsonConvert.SerializeObject(config, Formatting.Indented)); Log($"✓ Config disimpan ke {Path.GetFileName(path)}"); } catch (Exception ex) { Log($"✗ Gagal simpan config: {ex.Message}"); } }

        private void BtnSaveConfig_Click(object sender, RoutedEventArgs e) { if (string.IsNullOrEmpty(currentConfigPath)) { BtnSaveAsConfig_Click(sender, e); return; } SaveToFile(currentConfigPath); }
        private void BtnSaveAsConfig_Click(object sender, RoutedEventArgs e) { try { var sfd = new SaveFileDialog { Filter = "JSON files|*.json", Title = "Simpan Config Sebagai" }; if (sfd.ShowDialog() == true) { currentConfigPath = sfd.FileName; this.Title = $"Bot Manager — {Path.GetFileName(currentConfigPath)}"; SaveToFile(currentConfigPath); } } catch (Exception ex) { Log($"✗ Gagal Save As: {ex.Message}"); } }

        private void BtnLoadConfig_Click(object sender, RoutedEventArgs e) { try { var ofd = new OpenFileDialog { Filter = "JSON files|*.json", Title = "Muat Config" }; if (ofd.ShowDialog() != true) return; var config = JsonConvert.DeserializeObject<AppConfig>(File.ReadAllText(ofd.FileName)); if (config == null) return; if (rbFDCrew != null) rbFDCrew.IsChecked = config.IsFDCrewMode; if (rbDaily != null) rbDaily.IsChecked = !config.IsFDCrewMode; if (chkPerBotCastle != null) chkPerBotCastle.IsChecked = config.PerBotCastle; if (chkPerBotBurn != null) chkPerBotBurn.IsChecked = config.PerBotBurn; if (chkLoopMissions != null) chkLoopMissions.IsChecked = config.LoopMissionsEnabled; if (cmbCastle != null && !string.IsNullOrEmpty(config.SelectedCastle)) cmbCastle.SelectedItem = config.SelectedCastle; if (txtGlobalBurn != null) txtGlobalBurn.Text = string.IsNullOrEmpty(config.GlobalBurn) ? "1" : config.GlobalBurn; if (txtWindowKeyword != null) txtWindowKeyword.Text = config.WindowKeyword; if (txtPollInterval != null) txtPollInterval.Text = config.PollInterval; if (txtClickTimeout != null) txtClickTimeout.Text = config.ClickTimeout; if (txtStuckTimeout != null) txtStuckTimeout.Text = string.IsNullOrEmpty(config.StuckTimeout) ? "300" : config.StuckTimeout; if (txtWatchdogTimeout != null) txtWatchdogTimeout.Text = string.IsNullOrEmpty(config.WatchdogTimeout) ? "180" : config.WatchdogTimeout; if (config.NsPatchEnabled && chkNsPatch != null) { chkNsPatch.IsChecked = true; if (!string.IsNullOrEmpty(config.NsPatchFile)) { nsPatchFilePath = config.NsPatchFile; if (lblNsPatchPath != null) { lblNsPatchPath.Text = Path.GetFileName(nsPatchFilePath); lblNsPatchPath.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)); } } } if (pnlBotList != null) pnlBotList.Children.Clear(); botEntries.Clear(); foreach (var bot in config.Bots) { int charSlot = int.TryParse(bot.CharSlot, out int cs) ? cs : 1; string burnVal = string.IsNullOrEmpty(bot.Burn) ? "1" : bot.Burn; string loopVal = string.IsNullOrEmpty(bot.LoopEvery) ? "5" : bot.LoopEvery; AddBotRow(bot.BotCastle, bot.Username, bot.Password, charSlot, burnVal, loopVal); if (botEntries.Last() != null && botEntries.Last().PathTextBox != null) botEntries.Last().PathTextBox!.Text = bot.Path; } currentConfigPath = ofd.FileName; this.Title = $"Bot Manager — {Path.GetFileName(currentConfigPath)}"; UpdateBotCount(); Log($"✓ Config dimuat dari {Path.GetFileName(ofd.FileName)}"); } catch (Exception ex) { MessageBox.Show($"Gagal memuat: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error); } }

        private async Task ArrangeWindowsAsync()
        {
            string keyword = txtWindowKeyword?.Text?.Trim() ?? "CMMhero";
            double screenHeight = SystemParameters.WorkArea.Height;

            await Task.Run(() =>
            {
                try
                {
                    var handles = new List<IntPtr>();

                    EnumWindows((hwnd, lParam) =>
                    {
                        if (IsWindowVisible(hwnd))
                        {
                            int length = GetWindowTextLength(hwnd);
                            if (length > 0) { var sb = new System.Text.StringBuilder(length + 1); GetWindowText(hwnd, sb, sb.Capacity); if (sb.ToString().IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) handles.Add(hwnd); }
                        }
                        return true;
                    }, IntPtr.Zero);

                    if (handles.Count == 0) return;
                    int startX = 10, startY = 10, offsetX = 40, offsetY = 35, newColumnSpacing = 300;
                    int currentX = startX, currentY = startY, currentColumnStartX = startX;
                    bool clickedAny = false;
                    foreach (var hwnd in handles)
                    {
                        if (GetWindowRect(hwnd, out RECT rect))
                        {
                            int w = rect.Right - rect.Left;
                            if (w > 850)
                            {
                                GetCursorPos(out POINT originalMousePos);
                                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                                Thread.Sleep(50);
                                GetWindowRect(hwnd, out rect);
                                int gearX = rect.Left + 785; int gearY = rect.Bottom - 25;
                                SetCursorPos(gearX, gearY); mouse_event(0x0002 | 0x0004, 0, 0, 0, 0);
                                SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
                                SetCursorPos(originalMousePos.X, originalMousePos.Y);
                                clickedAny = true;
                            }
                        }
                    }
                    if (clickedAny) Thread.Sleep(400);
                    IntPtr hdwp = BeginDeferWindowPos(handles.Count);
                    if (hdwp != IntPtr.Zero)
                    {
                        foreach (var hwnd in handles) { if (GetWindowRect(hwnd, out RECT rect)) { int w = rect.Right - rect.Left; int h = rect.Bottom - rect.Top; if (currentY + h > screenHeight) { currentY = startY; currentColumnStartX += newColumnSpacing; currentX = currentColumnStartX; } hdwp = DeferWindowPos(hdwp, hwnd, IntPtr.Zero, currentX, currentY, w, h, SWP_NOZORDER | SWP_SHOWWINDOW); currentX += offsetX; currentY += offsetY; } }
                        EndDeferWindowPos(hdwp);
                    }
                    Dispatcher.Invoke(() => Log($"🔲 {handles.Count} window ditata dengan Ultra-Fast Mode."));
                }
                catch (Exception ex) { Dispatcher.Invoke(() => Log($"✗ Gagal menata layar: {ex.Message}")); }
            });
        }

        private async void BtnArrangeWindows_Click(object sender, RoutedEventArgs e)
        {
            isAutoArrangeOn = !isAutoArrangeOn;
            if (isAutoArrangeOn) { btnArrange.Background = new SolidColorBrush(Color.FromRgb(0, 144, 74)); btnArrange.Foreground = new SolidColorBrush(Color.FromRgb(255, 255, 255)); btnArrange.Content = "🔲 Rapikan Bot: ON"; await ArrangeWindowsAsync(); }
            else { btnArrange.Background = new SolidColorBrush(Color.FromRgb(0, 24, 32)); btnArrange.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)); btnArrange.Content = "🔲 Rapikan Bot"; Log("ℹ Auto-Tata Layar dinonaktifkan."); }
        }

        private async void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (isRunning) return;
                var validBots = new List<BotEntry>();
                foreach (var b in botEntries) { if (b != null && b.PathTextBox != null && !string.IsNullOrWhiteSpace(b.PathTextBox.Text)) validBots.Add(b); }
                if (validBots.Count == 0) { MessageBox.Show("Tambahkan minimal 1 bot dengan path valid."); return; }

                SetStatusRunning();
                if (btnStart != null) btnStart.IsEnabled = false; if (btnRelog != null) btnRelog.IsEnabled = true; if (btnStop != null) btnStop.IsEnabled = true; if (btnRestart != null) btnRestart.IsEnabled = true; if (btnPauseResume != null) btnPauseResume.IsEnabled = true;

                foreach (var en in validBots) { en.IsRunning = true; SetBotDot(en, true); }

                UpdateBotCount(); SetProgressWidth(1.0); StartUptime();

                cts = new CancellationTokenSource();

                bool isFDCrew = rbFDCrew != null && rbFDCrew.IsChecked == true;
                if (isFDCrew) StartFDPolling();

                string globalCastle = "Hiroshima"; if (cmbCastle != null && cmbCastle.SelectedItem != null) globalCastle = cmbCastle.SelectedItem.ToString() ?? "Hiroshima";
                string globalBurn = txtGlobalBurn?.Text?.Trim() ?? "1";
                bool perBotCastle = chkPerBotCastle != null && chkPerBotCastle.IsChecked == true; bool perBotBurn = chkPerBotBurn != null && chkPerBotBurn.IsChecked == true;
                bool useNsPatch = chkNsPatch != null && chkNsPatch.IsChecked == true;

                if (useNsPatch)
                {
                    if (string.IsNullOrEmpty(nsPatchFilePath)) { MessageBox.Show("NS Patch dicentang, tapi file patch belum dipilih!", "Peringatan", MessageBoxButton.OK, MessageBoxImage.Warning); SetStatusIdle(); ResetButtons(); return; }
                    if (!File.Exists(nsPatchFilePath)) { MessageBox.Show("File NS Patch tidak ditemukan.", "Error", MessageBoxButton.OK, MessageBoxImage.Error); SetStatusIdle(); ResetButtons(); return; }
                }

                bool loopMissionsOn = chkLoopMissions != null && chkLoopMissions.IsChecked == true;
                string keyword = txtWindowKeyword != null && !string.IsNullOrWhiteSpace(txtWindowKeyword.Text) ? txtWindowKeyword.Text.Trim() : "CMMhero";
                double poll = 2.0; if (txtPollInterval != null && double.TryParse(txtPollInterval.Text, out double p)) poll = p;
                double timeout = 120.0; if (txtClickTimeout != null && double.TryParse(txtClickTimeout.Text, out double t)) timeout = t;
                string globalStuck = txtStuckTimeout != null && !string.IsNullOrWhiteSpace(txtStuckTimeout.Text) ? txtStuckTimeout.Text.Trim() : "300";
                string globalWatchdog = txtWatchdogTimeout != null && !string.IsNullOrWhiteSpace(txtWatchdogTimeout.Text) ? txtWatchdogTimeout.Text.Trim() : "180";

                var botInfos = new List<BotLaunchInfo>();
                foreach (var b in validBots)
                {
                    string pth = b.PathTextBox?.Text?.Trim() ?? ""; string usr = b.Username; string pwd = b.Password; string chr = (b.CharCombo?.SelectedItem as string) ?? "1"; string act = "Crew";
                    string cst = perBotCastle && b.CastleCombo?.SelectedItem != null ? (b.CastleCombo.SelectedItem.ToString() ?? globalCastle) : globalCastle;
                    string brn = perBotBurn ? (b.BurnTextBox?.Text?.Trim() ?? "1") : globalBurn;
                    string loopVal = b.LoopTextBox?.Text?.Trim() ?? "5"; if (string.IsNullOrEmpty(loopVal)) loopVal = "5";
                    botInfos.Add(new BotLaunchInfo { Path = pth, Username = usr, Password = pwd, CharSlot = chr, Activity = act, Burn = brn, Castle = cst, StuckTimeout = globalStuck, WatchdogTimeout = globalWatchdog, NsPatchGamePath = useNsPatch ? (nsPatchFilePath ?? "") : "", LoopMissions = loopMissionsOn, LoopEvery = loopVal });
                }

                Log($"ℹ Mode: {(isFDCrew ? "FD Crew" : "Daily")} | {validBots.Count} bot");
                launcher = new BotLauncher(Log, cts.Token) { Keyword = keyword, PollInterval = poll, ClickTimeout = timeout, IsFDCrewMode = isFDCrew };

                await Task.Run(async () =>
                {
                    if (isFDCrew) await launcher.LaunchFDCrewParallelAsync(botInfos);
                    else await launcher.LaunchDailySequentialAsync(botInfos);

                    if (isFDCrew) launcher.StartAutoResumeLoop();
                }, cts.Token);

                Dispatcher.Invoke(() => { Log("✅ Semua bot selesai diluncurkan."); if (isAutoArrangeOn) _ = ArrangeWindowsAsync(); });
            }
            catch (OperationCanceledException) { Log("⚠ Operasi dibatalkan."); ResetButtons(); }
            catch (Exception ex) { Log($"✗ Error Start: {ex.Message}"); ResetButtons(); }
        }

        private void BtnRelog_Click(object sender, RoutedEventArgs e) { if (!isRunning) return; Log("ℹ Menjalankan Relog manual..."); Task.Run(() => { launcher?.PerformRelog(); Dispatcher.Invoke(() => Log("✓ Relog selesai.")); }); }

        private void BtnPauseResume_Click(object sender, RoutedEventArgs e)
        {
            if (!isRunning || launcher == null) return;
            if (btnPauseResume != null) btnPauseResume.IsEnabled = false;
            bool wantPause = !isPaused;
            Log(wantPause ? "⏸ Mengirim sinyal Pause ke semua bot..." : "▶ Mengirim sinyal Resume ke semua bot...");
            Task.Run(async () =>
            {
                int hit = await launcher.PerformPauseResumeAsync(wantPause);
                Dispatcher.Invoke(() =>
                {
                    if (hit > 0)
                    {
                        if (wantPause) { isPaused = true; if (btnPauseResume != null) { btnPauseResume.Content = "▶ Resume"; btnPauseResume.Background = new SolidColorBrush(Color.FromRgb(0, 100, 60)); btnPauseResume.Foreground = new SolidColorBrush(Color.FromRgb(200, 255, 220)); } Log($"✓ Pause dikirim ke {hit} bot."); }
                        else { isPaused = false; if (btnPauseResume != null) { btnPauseResume.Content = "⏸ Pause"; btnPauseResume.Background = new SolidColorBrush(Color.FromRgb(96, 64, 0)); btnPauseResume.Foreground = new SolidColorBrush(Color.FromRgb(255, 233, 194)); } Log($"✓ Resume dikirim ke {hit} bot."); }
                    }
                    else { Log($"⚠ Tidak menemukan tombol {(wantPause ? "Pause" : "Resume")} di window bot."); }
                    if (btnPauseResume != null) btnPauseResume.IsEnabled = isRunning;
                });
            });
        }

        private void BtnRefreshFD_Click(object sender, RoutedEventArgs e) { if (launcher == null) { Log("⚠ Launcher belum aktif — start bot dulu."); return; } Log("🎌 Refresh FD status (debug mode)..."); _ = RefreshFDStatusAsync(verbose: true); }

        private async Task RefreshFDStatusAsync(bool verbose = false)
        {
            if (launcher == null) return;
            var procs = launcher.GetProcessSnapshot();
            if (procs.Count == 0) return;
            var hwndsByIndex = new List<(int idx, IntPtr hwnd)>();
            for (int i = 0; i < Math.Min(procs.Count, botEntries.Count); i++) { try { hwndsByIndex.Add((i, procs[i].MainWindowHandle)); } catch { } }
            var results = await Task.Run(() =>
            {
                var list = new List<(int idx, FDStatus s, string title, double atk, double def, int cw, int ch)>();
                foreach (var (idx, hwnd) in hwndsByIndex) { var d = FDDetector.DetectDebug(hwnd); list.Add((idx, d.status, d.title, d.atkScore, d.defScore, d.cw, d.ch)); }
                return list;
            });
            foreach (var (idx, s, title, atk, def, cw, ch) in results)
            {
                if (idx < 0 || idx >= botEntries.Count) continue;
                var entry = botEntries[idx];
                if (entry?.FDIcon == null) continue;
                switch (s)
                {
                    case FDStatus.Attacker: entry.FDIcon.Text = "⚔"; entry.FDIcon.Foreground = new SolidColorBrush(Color.FromRgb(255, 64, 64)); entry.FDIcon.ToolTip = $"Attacker (match {atk:F2})"; break;
                    case FDStatus.Defender: entry.FDIcon.Text = "🛡"; entry.FDIcon.Foreground = new SolidColorBrush(Color.FromRgb(80, 170, 255)); entry.FDIcon.ToolTip = $"Defender (match {def:F2})"; break;
                    default: entry.FDIcon.Text = "—"; entry.FDIcon.Foreground = ClrDim; entry.FDIcon.ToolTip = $"Unknown. Title: '{title}' | client {cw}x{ch} | atk={atk:F2} def={def:F2}"; break;
                }
                if (verbose) Log($"  [Bot {idx + 1}] title=\"{title}\" client={cw}x{ch} atk={atk:F2} def={def:F2} → {s}");
            }
        }

        private void StartFDPolling() { fdTimer.Stop(); fdTimer.Interval = TimeSpan.FromSeconds(3); fdTimer.Tick -= FDTimerTick; fdTimer.Tick += FDTimerTick; fdTimer.Start(); }
        private void StopFDPolling() { fdTimer.Stop(); fdTimer.Tick -= FDTimerTick; foreach (var en in botEntries) { if (en?.FDIcon != null) { en.FDIcon.Text = "—"; en.FDIcon.Foreground = ClrDim; en.FDIcon.ToolTip = "Status FD belum terdeteksi"; } } }
        private async void FDTimerTick(object? sender, EventArgs e) { try { await RefreshFDStatusAsync(); } catch { } }

        private void BtnStop_Click(object sender, RoutedEventArgs e)
        {
            if (!isRunning) return;
            Log("⚠ Menghentikan bot dan membersihkan RAM...");
            cts?.Cancel();
            var paths = botEntries.Select(b => b?.PathTextBox?.Text ?? "").ToList();
            launcher?.KillAllProcesses(paths);
            SetStatusIdle(); ResetButtons();
            if (isAutoArrangeOn) { isAutoArrangeOn = false; btnArrange.Background = new SolidColorBrush(Color.FromRgb(0, 24, 32)); btnArrange.Foreground = new SolidColorBrush(Color.FromRgb(0, 229, 255)); btnArrange.Content = "🔲 Rapikan Bot"; }
        }

        private void BtnRestart_Click(object sender, RoutedEventArgs e) { if (!isRunning) return; Log("ℹ Restart..."); cts?.Cancel(); var paths = botEntries.Select(b => b?.PathTextBox?.Text ?? "").ToList(); launcher?.KillAllProcesses(paths); SetStatusIdle(); ResetButtons(); BtnStart_Click(sender, e); }

        private void ResetButtons() => Dispatcher.Invoke(() => { if (btnStart != null) btnStart.IsEnabled = true; if (btnRelog != null) btnRelog.IsEnabled = false; if (btnStop != null) btnStop.IsEnabled = false; if (btnRestart != null) btnRestart.IsEnabled = true; if (btnPauseResume != null) { btnPauseResume.IsEnabled = false; btnPauseResume.Content = "⏸ Pause"; btnPauseResume.Background = new SolidColorBrush(Color.FromRgb(96, 64, 0)); btnPauseResume.Foreground = new SolidColorBrush(Color.FromRgb(255, 233, 194)); } isPaused = false; });
    }

    public class BotEntry
    {
        public TextBox? PathTextBox; public TextBox? UserPlain; public PasswordBox? UserHidden; public TextBox? PassPlain; public PasswordBox? PassHidden;
        public ComboBox? CharCombo; public TextBox? BurnTextBox; public ComboBox? CastleCombo; public TextBox? LoopTextBox; public Ellipse? StatusDot; public TextBlock? FDIcon; public Border? NumBorder;

        public ColumnDefinition? ColGapChar; public ColumnDefinition? ColChar;
        public ColumnDefinition? ColGapBurn; public ColumnDefinition? ColBurn;
        public ColumnDefinition? ColGapCastle; public ColumnDefinition? ColCastle;
        public ColumnDefinition? ColGapLoop; public ColumnDefinition? ColLoop;
        public ColumnDefinition? ColGapFd1; public ColumnDefinition? ColFd; public ColumnDefinition? ColGapFd2;

        public bool IsRunning;
        public string Username { get => UserPlain?.Text ?? ""; set { if (UserPlain != null) UserPlain.Text = value; if (UserHidden != null) UserHidden.Password = value; } }
        public string Password { get => PassPlain?.Text ?? ""; set { if (PassPlain != null) PassPlain.Text = value; if (PassHidden != null) PassHidden.Password = value; } }
    }

    public class BotLaunchInfo { public string Path = ""; public string Username = ""; public string Password = ""; public string CharSlot = "1"; public string Activity = "Crew"; public string Burn = "1"; public string Castle = ""; public string NsPatchGamePath = ""; public string StuckTimeout = "300"; public string WatchdogTimeout = "180"; public bool LoopMissions = false; public string LoopEvery = "5"; }
    public class AppConfig { public bool IsFDCrewMode; public bool PerBotCastle; public bool PerBotBurn; public string? SelectedCastle; public string? GlobalBurn; public string? WindowKeyword; public string? PollInterval; public string? ClickTimeout; public string? StuckTimeout; public string? WatchdogTimeout; public bool NsPatchEnabled; public string? NsPatchFile; public bool LoopMissionsEnabled; public List<BotConfig> Bots = new(); }
    public class BotConfig { public string Path = ""; public string Username = ""; public string Password = ""; public string CharSlot = "1"; public string Activity = "Crew"; public string Burn = "1"; public string BotCastle = ""; public string LoopEvery = "5"; }

    public static class JsonConfigEditor
    {
        public static void WriteSettingsJson(BotLaunchInfo info, Action<string?>? log)
        {
            try
            {
                if (info == null) return;
                string dir = Path.GetDirectoryName(info.Path) ?? "";
                string jsonPath = Path.Combine(dir, "settings.json");

                JObject obj = new JObject();
                if (File.Exists(jsonPath)) { try { obj = JObject.Parse(File.ReadAllText(jsonPath)); } catch { } }

                if (!string.IsNullOrEmpty(info.Username)) obj["UsernameInput"] = info.Username;
                if (!string.IsNullOrEmpty(info.Password)) obj["PasswordInput"] = info.Password;
                if (!string.IsNullOrEmpty(info.NsPatchGamePath)) obj["GamePath"] = info.NsPatchGamePath;

                obj["AutoLogin"] = true; obj["AutoStart"] = false; obj["AutoStartBot"] = false;
                if (int.TryParse(info.StuckTimeout, out int stuckVal)) obj["TimeoutStuck"] = stuckVal;
                obj["LoopMissions"] = info.LoopMissions;
                if (int.TryParse(info.LoopEvery, out int loopVal) && loopVal > 0) obj["LoopEvery"] = loopVal; else obj["LoopEvery"] = 5;

                obj["CharSelect"] = info.CharSlot;
                if (int.TryParse(info.CharSlot, out int c)) obj["Char"] = c;

                string actualUser = string.IsNullOrEmpty(info.Username) ? "Default" : info.Username;
                string[] targets = { "Default", actualUser };

                obj["Mission"] = "Crew";
                if (obj["Missions"] == null || obj["Missions"]!.Type != JTokenType.Array) obj["Missions"] = new JArray(MainWindow.AllCmmMissions);
                if (obj["Crew"] == null || obj["Crew"]!.Type != JTokenType.Array) obj["Crew"] = new JArray(MainWindow.CastleNames);
                if (obj["MissionsUsername"] == null || obj["MissionsUsername"]!.Type != JTokenType.Object) obj["MissionsUsername"] = new JObject(); var mRoot = (JObject)obj["MissionsUsername"]!;
                if (obj["CrewListUsername"] == null || obj["CrewListUsername"]!.Type != JTokenType.Object) obj["CrewListUsername"] = new JObject(); var cRoot = (JObject)obj["CrewListUsername"]!;
                if (obj["BurnLimitUsername"] == null || obj["BurnLimitUsername"]!.Type != JTokenType.Object) obj["BurnLimitUsername"] = new JObject(); var blRoot = (JObject)obj["BurnLimitUsername"]!;
                if (obj["EnableBurnUsername"] == null || obj["EnableBurnUsername"]!.Type != JTokenType.Object) obj["EnableBurnUsername"] = new JObject(); var ebRoot = (JObject)obj["EnableBurnUsername"]!;

                foreach (string profile in targets)
                {
                    if (mRoot[profile] == null || mRoot[profile]!.Type != JTokenType.Object) mRoot[profile] = new JObject(); var mUser = (JObject)mRoot[profile]!;
                    if (cRoot[profile] == null || cRoot[profile]!.Type != JTokenType.Object) cRoot[profile] = new JObject(); var cUser = (JObject)cRoot[profile]!;
                    if (blRoot[profile] == null || blRoot[profile]!.Type != JTokenType.Object) blRoot[profile] = new JObject(); var blUser = (JObject)blRoot[profile]!;
                    if (ebRoot[profile] == null || ebRoot[profile]!.Type != JTokenType.Object) ebRoot[profile] = new JObject(); var ebUser = (JObject)ebRoot[profile]!;

                    for (int i = 1; i <= 6; i++)
                    {
                        string slot = i.ToString(); bool active = (slot == info.CharSlot);
                        if (blUser[slot] == null || blUser[slot]!.Type != JTokenType.Object) blUser[slot] = new JObject();
                        if (ebUser[slot] == null || ebUser[slot]!.Type != JTokenType.Object) ebUser[slot] = new JObject();
                        if (active)
                        {
                            mUser[slot] = new JArray("Crew"); cUser[slot] = new JArray(info.Castle);
                            int.TryParse(info.Burn, out int burnInt);
                            foreach (var m in MainWindow.AllCmmMissions) { bool isCrew = (m == "Crew"); ((JObject)blUser[slot]!)[m] = isCrew ? burnInt : 0; ((JObject)ebUser[slot]!)[m] = isCrew && burnInt > 0; }
                        }
                        else
                        {
                            mUser[slot] = new JArray(); cUser[slot] = new JArray();
                            foreach (var m in MainWindow.AllCmmMissions) { ((JObject)blUser[slot]!)[m] = 0; ((JObject)ebUser[slot]!)[m] = false; }
                        }
                    }
                }
                File.WriteAllText(jsonPath, obj.ToString(Formatting.Indented)); log?.Invoke($"✓ settings.json → profile:[{actualUser}] | stuck:{info.StuckTimeout}s");
            }
            catch (Exception ex) { log?.Invoke($"✗ Gagal tulis JSON: {ex.Message}"); }
        }

        public static void SyncDailySettingsJson(BotLaunchInfo info, Action<string?>? log)
        {
            try
            {
                if (info == null || string.IsNullOrEmpty(info.Path)) return;
                string dir = Path.GetDirectoryName(info.Path) ?? "";
                if (string.IsNullOrEmpty(dir)) return;
                string jsonPath = Path.Combine(dir, "settings.json");
                JObject obj = new JObject();

                if (File.Exists(jsonPath)) { try { obj = JObject.Parse(File.ReadAllText(jsonPath)); } catch { log?.Invoke("⚠ Format settings.json lama rusak, akan ditimpa sebagian."); } }

                if (!string.IsNullOrEmpty(info.Username)) obj["UsernameInput"] = info.Username;
                if (!string.IsNullOrEmpty(info.Password)) obj["PasswordInput"] = info.Password;

                if (!string.IsNullOrEmpty(info.NsPatchGamePath) && File.Exists(info.NsPatchGamePath))
                {
                    string oldGamePath = obj["GamePath"]?.ToString() ?? "Kosong";
                    obj["GamePath"] = info.NsPatchGamePath;
                    log?.Invoke($"✓ settings.json DIPATCH! GamePath: [{oldGamePath}] → [{info.NsPatchGamePath}]");
                }

                File.WriteAllText(jsonPath, obj.ToString(Formatting.Indented));
                log?.Invoke($"✓ Daily Sync: User/Pass diperbarui di {Path.GetFileName(dir)}");
            }
            catch (Exception ex) { log?.Invoke($"✗ FATAL Gagal Sync Daily JSON: {ex.Message}"); }
        }
    }

    public class BotLauncher
    {
        private readonly Action<string?> _log;
        private readonly CancellationToken _cancelToken;
        private readonly List<Process> _launchedProcesses = new();
        private PerformanceCounter? _cpuCounter;
        private static readonly SemaphoreSlim _mouseLock = new SemaphoreSlim(1, 1);

        public string Keyword = "CMMhero";
        public double PollInterval = 2;
        public double ClickTimeout = 120;
        public bool IsFDCrewMode { get; set; } = true;

        [DllImport("user32.dll")] static extern void mouse_event(uint f, uint dx, uint dy, uint d, int ei);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

        public BotLauncher(Action<string?> log, CancellationToken cancelToken) { _log = log; _cancelToken = cancelToken; }

        // FIX: Menggunakan Task.Delay agar tidak memblock UI Thread
        private async Task<float> GetCpuUsageAsync() { try { if (_cpuCounter == null) { _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total"); _cpuCounter.NextValue(); await Task.Delay(500, _cancelToken); } return _cpuCounter.NextValue(); } catch { return 0; } }
        private async Task WaitIfCpuHighAsync() { int retries = 0; while (await GetCpuUsageAsync() > 85.0f && !_cancelToken.IsCancellationRequested && retries < 15) { if (retries == 0) _log("🛡️ CPU > 85%! Menunda peluncuran sejenak..."); await Task.Delay(1500, _cancelToken); retries++; } }

        public async Task LaunchFDCrewParallelAsync(IList<BotLaunchInfo> bots)
        {
            if (bots == null) return; _launchedProcesses.Clear(); var knownHwnds = new HashSet<IntPtr>(); var processWindows = new List<(BotLaunchInfo info, Process proc, IntPtr hwnd, int index)>();
            _log("⚡ FD Crew: Membuka jendela game...");

            for (int i = 0; i < bots.Count; i++)
            {
                if (_cancelToken.IsCancellationRequested) break; var info = bots[i]; if (info == null) continue;
                var procData = await LaunchSingleBotAsync(info, i + 1, knownHwnds);
                if (procData.p != null) { _launchedProcesses.Add(procData.p); knownHwnds.Add(procData.h); processWindows.Add((info, procData.p, procData.h, i + 1)); _log($"✓ [{i + 1}] Memuat game..."); }
                await Task.Delay(1000, _cancelToken);
            }

            if (processWindows.Count == 0) return; _log("⏳ Watchdog Aktif: Memantau loading bot...");
            var monitorTasks = processWindows.Select(async item => { bool isReady = await WaitForWindowReadyWithRestartAsync(item.info, item.proc, item.hwnd, item.index); if (isReady) _log($"✓ [{item.index}] Siap."); });
            await Task.WhenAll(monitorTasks);

            _log($"✓ {processWindows.Count} bot idle. START bersamaan...");
            var startTasks = processWindows.Select(item => ClickStartOnWindowAsync(item.proc)); await Task.WhenAll(startTasks);
        }

        private async Task<(Process? p, IntPtr h)> LaunchSingleBotAsync(BotLaunchInfo info, int index, HashSet<IntPtr> known)
        {
            if (IsFDCrewMode) JsonConfigEditor.WriteSettingsJson(info, _log);
            else JsonConfigEditor.SyncDailySettingsJson(info, _log);

            await WaitIfCpuHighAsync();
            try { var proc = Process.Start(new ProcessStartInfo(info.Path) { UseShellExecute = true }); if (proc != null) { var hwnd = WaitForWindow(Keyword, known, 30); return (proc, hwnd); } } catch (Exception ex) { _log($"✗ Gagal [{index}]: {ex.Message}"); }
            return (null, IntPtr.Zero);
        }

        private async Task<bool> WaitForWindowReadyWithRestartAsync(BotLaunchInfo info, Process proc, IntPtr hwnd, int index)
        {
            int stuckLimit = int.TryParse(info.WatchdogTimeout, out int s) ? s : 180; var endTime = DateTime.Now.AddSeconds(stuckLimit);
            while (DateTime.Now < endTime)
            {
                if (_cancelToken.IsCancellationRequested) return false;
                try { if (proc == null || proc.HasExited) return false; proc.Refresh(); string title = (proc.MainWindowTitle ?? "").ToLower(); if (!string.IsNullOrEmpty(title) && (title.Contains("idle") || title.Contains("crew") || title.Contains("village"))) return true; } catch { return false; }
                await Task.Delay(1000, _cancelToken);
            }

            _log($"⚠️ [{index}] Stuck di opening! Memulai Smart Restart...");
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            _launchedProcesses.Remove(proc);

            await Task.Delay(2000);
            var retryKnown = new HashSet<IntPtr>(); var procData = await LaunchSingleBotAsync(info, index, retryKnown);
            if (procData.p != null) { _launchedProcesses.Add(procData.p); return await WaitForWindowReadyWithRestartAsync(info, procData.p, procData.h, index); }
            return false;
        }

        public async Task LaunchDailySequentialAsync(IList<BotLaunchInfo> bots)
        {
            if (bots == null) return; _launchedProcesses.Clear(); _log("ℹ Daily: Membuka bot satu per satu (Tanpa Auto-Start).");

            for (int i = 0; i < bots.Count; i++)
            {
                if (_cancelToken.IsCancellationRequested) break; var info = bots[i]; if (info == null) continue;
                var (p, h) = await LaunchSingleBotAsync(info, i + 1, GetBotWindowHandles());

                if (p != null)
                {
                    _launchedProcesses.Add(p);
                    bool ready = await WaitForWindowReadyWithRestartAsync(info, p, h, i + 1);
                    if (ready) _log($"✓ [{i + 1}] Bot Idle. Dikendalikan oleh CMM.");
                    else _log($"⚠ [{i + 1}] Gagal menuju Idle.");
                }
                await Task.Delay(1000, _cancelToken);
            }
            _log("✓ Semua bot Daily sudah diluncurkan.");
        }

        public void StartAutoResumeLoop()
        {
            _log("🛡️ Pemantau Latar Belakang diaktifkan.");
            Task.Run(async () =>
            {
                while (!_cancelToken.IsCancellationRequested)
                {
                    var currentProcesses = _launchedProcesses.ToArray();
                    foreach (var proc in currentProcesses) { try { if (proc == null || proc.HasExited) continue; proc.Refresh(); string title = (proc.MainWindowTitle ?? "").ToLower(); if (title.Contains("finished")) { _log($"🔄 Mendeteksi 'Finished', mengulang bot..."); var el = AutomationElement.FromHandle(proc.MainWindowHandle); if (el != null) { var btn = FindButton(el, "start"); if (btn != null) await PerformClickRawAsync(btn); } } } catch { } }
                    await Task.Delay(TimeSpan.FromSeconds(PollInterval), _cancelToken);
                }
            }, _cancelToken);
        }

        public List<Process> GetProcessSnapshot() { return _launchedProcesses.Where(p => p != null && !p.HasExited).ToList(); }

        public void PerformRelog() { if (_launchedProcesses.Count == 0) return; foreach (var proc in _launchedProcesses) { try { if (proc == null || proc.HasExited) continue; var hwnd = proc.MainWindowHandle; if (hwnd == IntPtr.Zero) continue; var el = AutomationElement.FromHandle(hwnd); if (el == null) continue; var btn = FindButton(el, "relog"); if (btn != null) { _ = PerformClickRawAsync(btn); } } catch { } } }

        public async Task<int> PerformPauseResumeAsync(bool wantPause)
        {
            if (_launchedProcesses.Count == 0) return 0;
            string target = wantPause ? "pause" : "resume";
            int hit = 0;
            foreach (var proc in _launchedProcesses) { try { if (proc == null || proc.HasExited) continue; var hwnd = proc.MainWindowHandle; if (hwnd == IntPtr.Zero) continue; var el = AutomationElement.FromHandle(hwnd); if (el == null) continue; AutomationElement? btn = FindButton(el, target); if (btn == null) { await Task.Delay(80); btn = FindButton(el, target); } if (btn != null) { await PerformClickRawAsync(btn); hit++; } } catch { } }
            return hit;
        }

        public void KillAllProcesses(List<string>? exePaths)
        {
            foreach (var proc in _launchedProcesses) { try { if (proc != null && !proc.HasExited) { proc.Kill(true); proc.WaitForExit(1000); } proc?.Dispose(); } catch { } }
            _launchedProcesses.Clear(); _cpuCounter?.Dispose();
            if (exePaths != null) { foreach (var path in exePaths) { try { if (string.IsNullOrWhiteSpace(path)) continue; string exeName = Path.GetFileNameWithoutExtension(path); var zombies = Process.GetProcessesByName(exeName); foreach (var zombie in zombies) { try { zombie.Kill(true); } catch { } } } catch { } } }
        }

        private IntPtr WaitForWindow(string keyword, HashSet<IntPtr> known, int timeoutSec) { var end = DateTime.Now.AddSeconds(timeoutSec); while (DateTime.Now < end) { if (_cancelToken.IsCancellationRequested) return IntPtr.Zero; var current = GetBotWindowHandles(); var newOne = current.FirstOrDefault(h => !known.Contains(h)); if (newOne != IntPtr.Zero) return newOne; Thread.Sleep(500); } return IntPtr.Zero; }
        private HashSet<IntPtr> GetBotWindowHandles() { int currentProcessId = Process.GetCurrentProcess().Id; var handles = new HashSet<IntPtr>(); var processes = Process.GetProcesses(); foreach (var proc in processes) { try { if (proc.Id == currentProcessId) continue; if (proc != null && proc.MainWindowHandle != IntPtr.Zero && (proc.MainWindowTitle ?? "").IndexOf(Keyword, StringComparison.OrdinalIgnoreCase) >= 0) { handles.Add(proc.MainWindowHandle); } } catch { } finally { proc?.Dispose(); } } return handles; }

        private async Task ClickStartOnWindowAsync(Process proc)
        {
            var end = DateTime.Now.AddSeconds(ClickTimeout); AutomationElement? startBtn = null; int fastPollCount = 0;
            while (DateTime.Now < end) { if (_cancelToken.IsCancellationRequested) return; try { if (proc == null) return; proc.Refresh(); var hwnd = proc.MainWindowHandle; if (hwnd != IntPtr.Zero && !string.IsNullOrEmpty(proc.MainWindowTitle)) { var el = AutomationElement.FromHandle(hwnd); if (el != null) { startBtn = FindButton(el, "start"); if (startBtn != null) break; } } } catch { } if (fastPollCount < 10) { await Task.Delay(500, _cancelToken); fastPollCount++; } else await Task.Delay(TimeSpan.FromSeconds(PollInterval), _cancelToken); }
            if (startBtn != null) await PerformClickRawAsync(startBtn);
        }

        private AutomationElement? FindButton(AutomationElement root, string keyword) { try { if (root == null || string.IsNullOrEmpty(keyword)) return null; var nameCond = new PropertyCondition(AutomationElement.NameProperty, keyword, PropertyConditionFlags.IgnoreCase); var fastResult = root.FindFirst(TreeScope.Descendants, nameCond); if (fastResult != null) return fastResult; var cond = new PropertyCondition(AutomationElement.IsInvokePatternAvailableProperty, true); foreach (AutomationElement el in root.FindAll(TreeScope.Descendants, cond)) { if (el != null) { string combined = ((el.Current.Name ?? "") + (el.Current.AutomationId ?? "") + (el.Current.ClassName ?? "")).ToLower(); if (combined.Contains(keyword)) return el; } } } catch { } return null; }

        public async Task PerformClickRawAsync(AutomationElement element) { try { if (element == null) return; if (element.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern)) { ((InvokePattern)pattern).Invoke(); return; } await _mouseLock.WaitAsync(_cancelToken); try { var rect = element.Current.BoundingRectangle; int x = (int)(rect.Left + rect.Width / 2), y = (int)(rect.Top + rect.Height / 2); SetCursorPos(x, y); mouse_event(0x0002 | 0x0004, 0, 0, 0, 0); } finally { _mouseLock.Release(); } } catch { } }
    }

    public enum FDStatus { Unknown, Attacker, Defender }
    public static class FDDetector
    {
        private const double MATCH_THRESHOLD = 0.6;
        private const int SX = 0, SY = 30, SW = 120, SH = 130;

        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowTextLength(IntPtr hWnd);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

        private static CvMat? _tplAttack;
        private static CvMat? _tplDefend;
        private static readonly object _tplLock = new();

        private static void EnsureTemplatesLoaded()
        {
            if (_tplAttack != null && _tplDefend != null) return;
            lock (_tplLock) { if (_tplAttack == null) _tplAttack = LoadEmbedded("Attack.png"); if (_tplDefend == null) _tplDefend = LoadEmbedded("Defend.png"); }
        }

        private static CvMat? LoadEmbedded(string fileName)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string[] candidates = { $"CSharpAppLauncher.{fileName}", $"CSharpAppLauncher.Resources.{fileName}", fileName };
                Stream? stream = null;
                foreach (var n in candidates) { stream = asm.GetManifestResourceStream(n); if (stream != null) break; }
                if (stream == null) { foreach (var n in asm.GetManifestResourceNames()) { if (n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase)) { stream = asm.GetManifestResourceStream(n); break; } } }
                if (stream == null) return null;
                using var ms = new MemoryStream(); stream.CopyTo(ms); var bytes = ms.ToArray();
                return Cv2.ImDecode(bytes, CvImreadModes.Color);
            }
            catch { return null; }
        }

        private static string GetTitle(IntPtr hwnd) { try { int len = GetWindowTextLength(hwnd); if (len <= 0) return ""; var sb = new System.Text.StringBuilder(len + 4); GetWindowText(hwnd, sb, sb.Capacity); return sb.ToString(); } catch { return ""; } }

        public static FDStatus Detect(IntPtr hwnd) { var d = DetectDebug(hwnd); return d.status; }

        public static (FDStatus status, string title, double atkScore, double defScore, int cw, int ch) DetectDebug(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return (FDStatus.Unknown, "", 0, 0, 0, 0);
            try
            {
                string title = GetTitle(hwnd); string tl = title.ToLowerInvariant();
                bool inCrew = tl.Contains("crew battle") || tl.Contains("crew village");
                if (!inCrew) return (FDStatus.Unknown, title, 0, 0, 0, 0);

                EnsureTemplatesLoaded();
                if (_tplAttack == null && _tplDefend == null) return (FDStatus.Unknown, title, 0, 0, 0, 0);

                if (!GetClientRect(hwnd, out RECT cr)) return (FDStatus.Unknown, title, 0, 0, 0, 0);
                int cw = cr.Right - cr.Left, ch = cr.Bottom - cr.Top;
                if (cw < 100 || ch < 100) return (FDStatus.Unknown, title, 0, 0, cw, ch);

                using var bmp = new GdiBitmap(cw, ch, GdiPixelFormat.Format32bppArgb);
                using (var g = GdiGraphics.FromImage(bmp)) { IntPtr hdc = g.GetHdc(); try { if (!PrintWindow(hwnd, hdc, 0x2)) return (FDStatus.Unknown, title, 0, 0, cw, ch); } finally { g.ReleaseHdc(hdc); } }

                using var fullMat = BitmapConverter.ToMat(bmp);
                if (fullMat.Empty()) return (FDStatus.Unknown, title, 0, 0, cw, ch);

                using var fullBgr = new CvMat();
                if (fullMat.Channels() == 4) Cv2.CvtColor(fullMat, fullBgr, CvColorConversionCodes.BGRA2BGR); else fullMat.CopyTo(fullBgr);

                int x0 = Math.Max(0, SX), y0 = Math.Max(0, SY); int x1 = Math.Min(cw, SX + SW), y1 = Math.Min(ch, SY + SH);
                if (x1 - x0 < 20 || y1 - y0 < 20) return (FDStatus.Unknown, title, 0, 0, cw, ch);
                using var roi = new CvMat(fullBgr, new CvRect(x0, y0, x1 - x0, y1 - y0));

                double atkScore = MatchScore(roi, _tplAttack); double defScore = MatchScore(roi, _tplDefend);

                FDStatus s = FDStatus.Unknown;
                if (atkScore >= MATCH_THRESHOLD || defScore >= MATCH_THRESHOLD) { s = atkScore >= defScore ? FDStatus.Attacker : FDStatus.Defender; }
                return (s, title, atkScore, defScore, cw, ch);
            }
            catch { return (FDStatus.Unknown, "", 0, 0, 0, 0); }
        }

        private static double MatchScore(CvMat roi, CvMat? template)
        {
            if (template == null || template.Empty()) return 0;
            if (template.Width > roi.Width || template.Height > roi.Height) return 0;
            try { using var result = new CvMat(); Cv2.MatchTemplate(roi, template, result, CvTemplateMatchModes.CCoeffNormed); Cv2.MinMaxLoc(result, out _, out double maxVal, out _, out _); return maxVal; } catch { return 0; }
        }
    }
}