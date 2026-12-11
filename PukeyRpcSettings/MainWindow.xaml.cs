using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace PukeyRpcSettings
{
    public partial class MainWindow : Window
    {
        private static readonly string[] Vars = { "level", "round", "turn", "wins", "cards", "handLimit", "myIntox", "myMax", "femIntox", "femMax", "cups" };
        private static readonly Dictionary<string, string> Sample = new()
        {
            ["level"] = "3", ["round"] = "11", ["turn"] = "4", ["wins"] = "5", ["cards"] = "2", ["handLimit"] = "4",
            ["myIntox"] = "12", ["myMax"] = "36", ["femIntox"] = "40", ["femMax"] = "117", ["cups"] = "3"
        };

        private ConfigService? _cfg;
        private string? _win64;
        private string ModDir => _win64 == null ? "" : Path.Combine(_win64, "ue4ss", "Mods", "PukeyRpc");
        private bool _loading;
        private bool _exiting;
        private TextBox? _lastTpl;
        private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(1500) };
        private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
        private Forms.NotifyIcon? _tray;
        private Forms.ToolStripMenuItem? _trayToggle;

        private bool TR => (_cfg?.Str("language", "TR") ?? "TR").ToUpperInvariant() != "EN";
        private string L(string tr, string en) => TR ? tr : en;
        private string Lang => TR ? "TR" : "EN";
        private string Screen => RbPause.IsChecked == true ? "pause" : RbMatch.IsChecked == true ? "match" : RbSearch.IsChecked == true ? "search" : "menu";

        public MainWindow()
        {
            InitializeComponent();
            _lastTpl = TbDetails;
            VersionText.Text = "v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.1.0");
            foreach (var v in Vars)
            {
                var b = new Button { Content = "{" + v + "}", Style = (Style)FindResource("Chip") };
                var name = v;
                b.Click += (_, _) => InsertVar(name);
                Chips.Children.Add(b);
            }
            _debounce.Tick += (_, _) => { _debounce.Stop(); try { _cfg?.Save(); } catch (Exception e) { LblImgStatus.Text = e.Message; } };
            _tick.Tick += (_, _) => Refresh();
            SetupTray();
            Locate(false);
            LoadUi();
            LoadGameIcon();
            _tick.Start();
        }

        // ---------- engine (Discord presence runs inside this app; no PowerShell, no console) ----------
        private PresenceEngine? _engine;
        private bool _gameSeen;

        private void EnsureEngine()
        {
            if (_cfg == null || _engine != null) return;
            _engine = new PresenceEngine(ModDir);
            _engine.Start();
        }

        // The game's own icon is read from the user's installed game; it is not redistributed with this app.
        private void LoadGameIcon()
        {
            try
            {
                if (_win64 == null) return;
                var root = Directory.GetParent(_win64)?.Parent?.Parent?.FullName; // ...\PUKEY_GODDESS_SHOT_TRICK (game root)
                var candidates = new[]
                {
                    root == null ? "" : Path.Combine(root, GameLocator.GameFolder + ".exe"),
                    Path.Combine(_win64, "PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe")
                };
                foreach (var exe in candidates)
                {
                    if (!File.Exists(exe)) continue;
                    using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                    if (ico == null) continue;
                    var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    PvGameIcon.Source = src; PvEmoji.Visibility = Visibility.Collapsed;
                    return;
                }
            }
            catch { /* keep the emoji fallback */ }
        }

        private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // Ctrl+Shift+D reveals the developer log tab
            if (e.Key == System.Windows.Input.Key.D && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                NavLog.Visibility = NavLog.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                e.Handled = true;
            }
        }

        // ---------- setup ----------
        private void Locate(bool ask)
        {
            _win64 = GameLocator.FindWin64();
            if (_win64 == null && ask)
            {
                using var dlg = new Forms.FolderBrowserDialog { Description = L("Oyun klasörünü seç (PUKEY_GODDESS_SHOT_TRICK içeren klasör)", "Choose the game folder (the one containing PUKEY_GODDESS_SHOT_TRICK)") };
                if (dlg.ShowDialog() == Forms.DialogResult.OK) _win64 = GameLocator.Win64FromGameRoot(dlg.SelectedPath);
            }
            if (_win64 != null)
            {
                GameLocator.Remember(_win64);
                var c = new ConfigService(ModDir);
                if (c.Exists) { try { c.Load(); _cfg = c; } catch { _cfg = null; } } else _cfg = null;
            }
            else _cfg = null;
        }

        private void LoadUi()
        {
            _loading = true;
            try
            {
                bool ok = _cfg != null;
                foreach (var p in new UIElement[] { PLook, PTpl, PImage }) p.IsEnabled = ok;
                SwMaster.IsEnabled = ok; BtnRestartBridge.IsEnabled = ok;
                ApplyLanguage();
                if (ok)
                {
                    var c = _cfg!;
                    SwMaster.IsChecked = c.Bool("enabled", true);
                    RbTR.IsChecked = TR; RbEN.IsChecked = !TR;
                    SwTime.IsChecked = c.Bool("showTimestamp", true);
                    SwIntox.IsChecked = c.Bool("showIntoxication", true);
                    SlInterval.Value = Math.Max(5, c.Int("updateSeconds", 15));
                    var sb = c.Obj("storeButton");
                    SwStore.IsChecked = sb["enabled"]?.GetValue<bool>() ?? false;
                    TbStoreLabel.Text = sb["label"]?.GetValue<string>() ?? "Steam";
                    TbStoreUrl.Text = sb["url"]?.GetValue<string>() ?? "";
                    LoadTemplateBoxes();
                    ShowImage();
                }
                UpdateInterval();
                BuildSetupList();
            }
            finally { _loading = false; }
            Refresh();
        }

        // ---------- localization (Tag = "TR|EN") ----------
        private void ApplyLanguage()
        {
            void Walk(DependencyObject o)
            {
                foreach (var child in LogicalTreeHelper.GetChildren(o))
                {
                    if (child is not DependencyObject d) continue;
                    if (d is FrameworkElement fe && fe.Tag is string t && t.Contains('|'))
                    {
                        var parts = t.Split('|'); var s = TR ? parts[0] : parts[1];
                        if (fe is TextBlock tb) tb.Text = s; else if (fe is ContentControl cc) cc.Content = s;
                    }
                    Walk(d);
                }
            }
            Walk(this);
            if (_trayToggle != null) _trayToggle.Text = L("Aç / Kapat", "Toggle on / off");
            LblImgStatus.Text = "";
        }

        // ---------- navigation ----------
        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PStatus == null) return;
            PStatus.Visibility = NavStatus.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PLook.Visibility = NavLook.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PTpl.Visibility = NavTpl.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PImage.Visibility = NavImage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PSetup.Visibility = NavSetup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PLog.Visibility = NavLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (NavLog.IsChecked == true) ReadLog();
            if (NavSetup.IsChecked == true) BuildSetupList();
        }

        // ---------- status ----------
        private void Dot(System.Windows.Shapes.Ellipse e, string brush) => e.Fill = (Brush)FindResource(brush);

        private void Refresh()
        {
            if (_cfg == null)
            {
                LblGame.Text = L("Oyun klasörü bulunamadı. Kurulum sekmesinden seç.", "Game folder not found. Choose it in Setup.");
                Dot(DotGame, "Bad"); LblBridge.Text = ""; LblDiscord.Text = ""; PvDetails.Text = ""; PvState.Text = "";
                return;
            }
            EnsureEngine();
            bool game = _engine?.GameRunning ?? false;
            bool connected = _engine?.Connected ?? false;
            bool dc = BridgeControl.DiscordPipe();
            bool on = _cfg.Bool("enabled", true);

            // when the mod launched this app, quit with the game 
            // Checked straight from the process list (not the engine's 2s snapshot) so the app leaves right after the game.
            bool gameAlive = BridgeControl.GameRunning(_cfg.Str("gameProcess", "PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping"));
            if (gameAlive) _gameSeen = true;
            else if (_gameSeen && App.ExitWithGame) { ExitApp(); return; } // clears the Discord card, removes the tray icon, exits

            LblGame.Text = game ? L("Oyun çalışıyor", "Game is running") : L("Oyun kapalı", "Game is not running");
            Dot(DotGame, game ? "Good" : "Muted");
            LblBridge.Text = !on ? L("Presence kapalı", "Presence is off") : game ? L("Presence gönderiliyor", "Sending presence") : L("Oyun açılınca otomatik başlar", "Starts automatically when the game opens");
            Dot(DotBridge, !on ? "Muted" : game ? "Good" : "Muted");
            LblDiscord.Text = connected ? L("Discord'a bağlı", "Connected to Discord") : (dc ? L("Discord açık" + (game ? ", bağlanıyor…" : ""), "Discord is open" + (game ? ", connecting…" : "")) : L("Discord açık değil", "Discord is not running"));
            Dot(DotDiscord, connected ? "Good" : (dc ? "Warn" : "Bad"));

            if (game && !string.IsNullOrEmpty(_engine?.Details)) { PvDetails.Text = _engine!.Details; PvState.Text = _engine.State; }
            else
            {
                PvDetails.Text = Fill(_cfg.Template(Lang, "menu", "details")); PvState.Text = Fill(_cfg.Template(Lang, "menu", "state"));
            }
            if (!on) { PvDetails.Text = L("(kapalı — kartta bir şey görünmez)", "(off — nothing is shown on your card)"); PvState.Text = ""; }
            if (_trayToggle != null) _trayToggle.Checked = on;
        }

        private static string Fill(string t) => Regex.Replace(t ?? "", @"\{(\w+)\}", m => Sample.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

        private void Master_Click(object s, RoutedEventArgs e)
        {
            if (_cfg == null) return;
            _cfg.Set("enabled", SwMaster.IsChecked == true);
            SaveNow(); Refresh();
        }

        private void RestartBridge_Click(object s, RoutedEventArgs e)
        {
            _engine?.Reconnect();
        }

        private void SaveNow() { _debounce.Stop(); try { _cfg?.Save(); } catch (Exception ex) { MessageBox.Show(ex.Message, "DGR RPC"); } }
        private void SaveSoon() { _debounce.Stop(); _debounce.Start(); }

        // ---------- appearance ----------
        private void Lang_Click(object s, RoutedEventArgs e)
        {
            if (_loading || _cfg == null) return;
            _cfg.Set("language", RbEN.IsChecked == true ? "EN" : "TR");
            SaveNow(); _loading = true; ApplyLanguage(); LoadTemplateBoxes(); ShowImage(); _loading = false; BuildSetupList(); Refresh();
        }

        private void Look_Click(object s, RoutedEventArgs e)
        {
            if (_loading || _cfg == null) return;
            _cfg.Set("showTimestamp", SwTime.IsChecked == true);
            _cfg.Set("showIntoxication", SwIntox.IsChecked == true);
            _cfg.Obj("storeButton")["enabled"] = SwStore.IsChecked == true;
            ValidateStore(); SaveNow();
        }

        private void UpdateInterval() => LblInterval.Text = (int)SlInterval.Value + " " + L("sn", "s");

        private void Interval_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
        {
            if (LblInterval == null) return;
            UpdateInterval();
            if (_loading || _cfg == null) return;
            _cfg.Set("updateSeconds", (int)SlInterval.Value); SaveSoon();
        }

        private void Store_TextChanged(object s, TextChangedEventArgs e)
        {
            if (_loading || _cfg == null) return;
            var sb = _cfg.Obj("storeButton");
            sb["label"] = TbStoreLabel.Text; sb["url"] = TbStoreUrl.Text.Trim();
            ValidateStore(); SaveSoon();
        }

        private void ValidateStore()
        {
            bool bad = SwStore.IsChecked == true && !(Uri.TryCreate(TbStoreUrl.Text.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps);
            LblStoreErr.Text = bad ? L("Geçerli bir https:// adresi gir. Aksi halde buton gösterilmez.", "Enter a valid https:// address, otherwise the button is not shown.") : "";
        }

        // ---------- templates ----------
        private void LoadTemplateBoxes()
        {
            if (_cfg == null) return;
            bool was = _loading; _loading = true;
            TbDetails.Text = _cfg.Template(Lang, Screen, "details");
            TbState.Text = _cfg.Template(Lang, Screen, "state");
            _loading = was; UpdateTplPreview();
        }

        private void Screen_Click(object s, RoutedEventArgs e) => LoadTemplateBoxes();
        private void Tpl_Focus(object s, System.Windows.Input.KeyboardFocusChangedEventArgs e) => _lastTpl = (TextBox)s;

        private void Tpl_TextChanged(object s, TextChangedEventArgs e)
        {
            if (_loading || _cfg == null) return;
            _cfg.SetTemplate(Lang, Screen, "details", TbDetails.Text);
            _cfg.SetTemplate(Lang, Screen, "state", TbState.Text);
            UpdateTplPreview(); SaveSoon();
        }

        private void UpdateTplPreview()
        {
            if (TplPvDetails == null) return;
            TplPvDetails.Text = Fill(TbDetails.Text); TplPvState.Text = Fill(TbState.Text);
            CntDetails.Text = $"{TbDetails.Text.Length}/128"; CntState.Text = $"{TbState.Text.Length}/128";
        }

        private void InsertVar(string name)
        {
            var tb = _lastTpl ?? TbDetails; var ins = "{" + name + "}";
            int i = tb.CaretIndex; tb.Text = tb.Text.Insert(i, ins); tb.CaretIndex = i + ins.Length; tb.Focus();
        }

        private void TplReset_Click(object s, RoutedEventArgs e)
        {
            if (_cfg == null) return;
            var d = Defaults(Lang, Screen);
            TbDetails.Text = d.details; TbState.Text = d.state;
        }

        private static (string details, string state) Defaults(string lang, string screen) => (lang, screen) switch
        {
            ("TR", "menu") => ("Ana menüde", "Pandemonium'a girmeye hazırlanıyor"),
            ("TR", "search") => ("LEVEL {level} · Pandemonium'da geziniyor", "Round {round}"),
            ("TR", "pause") => ("LEVEL {level} · Oyunu duraklattı", "Bir an soluklanıyor"),
            ("TR", "match") => ("LEVEL {level} · Femme ile içiyor", "Ben {myIntox}/{myMax} · Femme {femIntox}/{femMax}"),
            (_, "menu") => ("In the main menu", "Getting ready to enter Pandemonium"),
            (_, "search") => ("LEVEL {level} · Exploring Pandemonium", "Round {round}"),
            (_, "pause") => ("LEVEL {level} · Game paused", "Taking a breather"),
            _ => ("LEVEL {level} · Drinking with Femme", "Me {myIntox}/{myMax} · Femme {femIntox}/{femMax}")
        };

        // ---------- image ----------
        private void ShowImage()
        {
            if (_cfg == null) return;
            var url = _cfg.Str("userImageUrl");
            ImgPlaceholder.Text = L("Varsayılan resim", "Default image");
            if (string.IsNullOrEmpty(url)) { ImgPreview.Source = null; return; }
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.UriSource = new Uri(url); bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit();
                ImgPreview.Source = bi;
            }
            catch { ImgPreview.Source = null; }
        }

        private async void Pick_Click(object s, RoutedEventArgs e)
        {
            if (_cfg == null) return;
            var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*" };
            if (dlg.ShowDialog() != true) return;
            BtnPick.IsEnabled = BtnImgReset.IsEnabled = false;
            LblImgStatus.Foreground = (Brush)FindResource("Muted"); LblImgStatus.Text = L("Yükleniyor…", "Uploading…");
            string? tmp = null;
            try
            {
                tmp = ImageUploader.Prepare(dlg.FileName);
                var link = await ImageUploader.UploadAsync(tmp, _cfg.Str("uploadUrl", "https://catbox.moe/user/api.php"));
                _cfg.Set("userImageUrl", link); SaveNow(); ShowImage();
                LblImgStatus.Foreground = (Brush)FindResource("Good");
                LblImgStatus.Text = L("Tamam. Kartın birkaç saniye içinde güncellenir.", "Done. Your card updates in a few seconds.");
            }
            catch (Exception ex)
            {
                LblImgStatus.Foreground = (Brush)FindResource("Bad");
                LblImgStatus.Text = L("Hata: ", "Error: ") + ex.Message;
            }
            finally
            {
                try { if (tmp != null) File.Delete(tmp); } catch { }
                BtnPick.IsEnabled = BtnImgReset.IsEnabled = true;
            }
        }

        private void ImgReset_Click(object s, RoutedEventArgs e)
        {
            if (_cfg == null) return;
            _cfg.Set("userImageUrl", ""); SaveNow(); ShowImage();
            LblImgStatus.Foreground = (Brush)FindResource("Muted"); LblImgStatus.Text = L("Varsayılan resme dönüldü.", "Reverted to the default image.");
        }

        // ---------- setup / repair ----------
        private void BuildSetupList()
        {
            SetupList.Children.Clear();
            void Row(bool ok, string text)
            {
                var p = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                p.Children.Add(new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 0, 10, 0), Fill = (Brush)FindResource(ok ? "Good" : "Bad") });
                p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
                SetupList.Children.Add(p);
            }
            Row(_win64 != null, _win64 != null ? L("Oyun klasörü: ", "Game folder: ") + _win64 : L("Oyun klasörü bulunamadı", "Game folder not found"));
            if (_win64 == null) return;
            Row(File.Exists(Path.Combine(_win64, "dwmapi.dll")) && File.Exists(Path.Combine(_win64, "ue4ss", "UE4SS.dll")), "UE4SS");
            foreach (var f in new[] { @"Scripts\main.lua", "config.json", "enabled.txt" })
                Row(File.Exists(Path.Combine(ModDir, f)), L("Mod dosyası: ", "Mod file: ") + f);
            Row(File.Exists(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")), "Windows PowerShell");
            Row(BridgeControl.DiscordPipe(), L("Discord açık", "Discord is running"));
        }

        private void Folder_Click(object s, RoutedEventArgs e) { Locate(true); LoadUi(); }

        private void Repair_Click(object s, RoutedEventArgs e)
        {
            var payload = Path.Combine(AppContext.BaseDirectory, "payload");
            if (_win64 == null || !Directory.Exists(payload))
            {
                LblRepair.Text = _win64 == null ? L("Önce oyun klasörünü seç.", "Choose the game folder first.") : L("Onarım dosyaları bulunamadı (payload klasörü yok). Kurulumu yeniden çalıştır.", "Repair files not found (no payload folder). Re-run the installer.");
                return;
            }
            try
            {
                CopyTree(Path.Combine(payload, "Win64"), _win64, overwrite: false);
                CopyTree(Path.Combine(payload, "Mods", "PukeyRpc"), ModDir, overwrite: true, keep: new[] { "config.json" });
                File.WriteAllText(Path.Combine(ModDir, "enabled.txt"), "");
                LblRepair.Text = L("Onarıldı.", "Repaired.");
                Locate(false); LoadUi();
            }
            catch (Exception ex) { LblRepair.Text = L("Hata: ", "Error: ") + ex.Message; }
        }

        private static void CopyTree(string src, string dst, bool overwrite, string[]? keep = null)
        {
            if (!Directory.Exists(src)) return;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(src, f); var to = Path.Combine(dst, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                bool exists = File.Exists(to);
                if (exists && (!overwrite || (keep?.Contains(rel, StringComparer.OrdinalIgnoreCase) ?? false))) continue;
                File.Copy(f, to, true);
            }
        }

        // ---------- log ----------
        private void ReadLog()
        {
            try
            {
                var p = Path.Combine(ModDir, "bridge.log");
                if (!File.Exists(p)) { TbLog.Text = L("Henüz kayıt yok.", "No entries yet."); return; }
                using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8, true);
                var lines = sr.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
                TbLog.Text = string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 200)));
                TbLog.ScrollToEnd();
            }
            catch (Exception ex) { TbLog.Text = ex.Message; }
        }
        private void LogRefresh_Click(object s, RoutedEventArgs e) => ReadLog();
        private void LogCopy_Click(object s, RoutedEventArgs e) { try { Clipboard.SetText(TbLog.Text); } catch { } }

        // ---------- tray ----------
        private void SetupTray()
        {
            System.Drawing.Icon trayIcon = System.Drawing.SystemIcons.Application;
            try
            {
                var rs = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
                if (rs != null) trayIcon = new System.Drawing.Icon(rs.Stream);
            }
            catch { }
            _tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "DGR RPC", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            _trayToggle = new Forms.ToolStripMenuItem("Aç / Kapat") { CheckOnClick = false };
            _trayToggle.Click += (_, _) =>
            {
                if (_cfg == null) return;
                bool now = !_cfg.Bool("enabled", true); _cfg.Set("enabled", now); SaveNow();
                _loading = true; SwMaster.IsChecked = now; _loading = false; Refresh();
            };
            var open = new Forms.ToolStripMenuItem("DGR RPC");
            open.Click += (_, _) => ShowWindow();
            var quit = new Forms.ToolStripMenuItem("Exit");
            quit.Click += (_, _) => ExitApp();
            menu.Items.AddRange(new Forms.ToolStripItem[] { open, _trayToggle, new Forms.ToolStripSeparator(), quit });
            _tray.ContextMenuStrip = menu;
            _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); }; // single left click opens
        }

        private void ShowWindow() { Show(); WindowState = WindowState.Normal; Activate(); }

        /// <summary>
        /// Single exit path. A tray-only window was never shown, so Window.Closing is not raised on Shutdown();
        /// without this the Discord card and the tray icon would be left behind (ghost icon).
        /// </summary>
        private void ExitApp()
        {
            if (_disposed) return;
            _disposed = true; _exiting = true;
            try { _tick.Stop(); } catch { }
            try { _engine?.Dispose(); } catch { }   // sends the "clear presence" command
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            Application.Current.Shutdown();
        }
        private bool _disposed;

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_exiting) { e.Cancel = true; Hide(); return; } // close = minimize to tray
            if (!_disposed)
            {
                try { _engine?.Dispose(); } catch { }  // clears the Discord card
                try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            }
            base.OnClosing(e);
        }
    }
}
