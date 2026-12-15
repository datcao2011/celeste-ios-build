using System;
using System.Linq;
using System.Text;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using UIKit;

namespace celestemeow
{
    /// <summary>
    /// C# port of the SwiftUI launcher (CelesteLauncher/): shown BEFORE the
    /// game boots, inside SDL's UIApplication (Main.cs FakeMain), blocking the
    /// main run loop until LAUNCH. Reads/writes the same
    /// "CelesteLauncherConfig" NSUserDefaults JSON blob the Swift launcher,
    /// LauncherSettings.cs and the native SDL overlay all share — so overlay
    /// changes apply live (NSUserDefaultsDidChange) and perf settings apply at
    /// the very next game boot.
    /// </summary>
    internal static class LauncherUI
    {
        internal const string DefaultsKey = "CelesteLauncherConfig";

        private static bool _launchRequested;
        private static UIWindow _window;

        public static void ShowAndWait()
        {
            try
            {
                if (!NSThread.Current.IsMainThread)
                {
                    Console.WriteLine("[LauncherUI] not on main thread; skipping launcher");
                    return;
                }

                NSMutableDictionary cfg = LoadConfig();
                if (!GetBool(cfg, "showLauncher", true))
                {
                    return;
                }

                _launchRequested = false;
                LauncherViewController vc = new LauncherViewController(TapLaunch, cfg);
                _window = CreateWindow(vc);

                while (!_launchRequested)
                {
                    NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(0.25));
                }

                if (_window != null)
                {
                    _window.Hidden = true;
                    _window.RootViewController = null;
                    _window = null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LauncherUI] skipped: " + ex.Message);
            }
        }

        private static void TapLaunch(NSMutableDictionary cfg)
        {
            // ISO-8601 string so the Swift side (.iso8601 strategy) still decodes it.
            cfg[new NSString("lastPlayed")] =
                new NSString(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
            SaveConfig(cfg);
            Haptic();
            _launchRequested = true;
        }

        private static UIWindow CreateWindow(UIViewController root)
        {
            UIWindow window = null;
            if (UIDevice.CurrentDevice.CheckSystemVersion(13, 0))
            {
                foreach (UIScene scene in UIApplication.SharedApplication.ConnectedScenes)
                {
                    UIWindowScene ws = scene as UIWindowScene;
                    if (ws != null)
                    {
                        window = new UIWindow(ws);
                        break;
                    }
                }
            }
            if (window == null)
            {
                window = new UIWindow(UIScreen.MainScreen.Bounds);
            }
            window.RootViewController = root;
            window.BackgroundColor = UIColor.Black;
            window.MakeKeyAndVisible();
            return window;
        }

        // ---------- config (tolerant: only touches keys we know) ----------

        internal static NSMutableDictionary LoadConfig()
        {
            NSData data = NSUserDefaults.StandardUserDefaults.DataForKey(DefaultsKey);
            if (data != null && (nuint)data.Length > 0)
            {
                NSError err;
                NSObject obj = NSJsonSerialization.Deserialize(data, NSJsonReadingOptions.AllowFragments, out err);
                NSDictionary dict = obj as NSDictionary;
                if (dict != null)
                {
                    return new NSMutableDictionary(dict);
                }
            }
            return new NSMutableDictionary();
        }

        internal static void SaveConfig(NSDictionary cfg)
        {
            try
            {
                string json = JsonEncode(cfg);
                NSData data = NSData.FromString(json, NSStringEncoding.UTF8);
                NSUserDefaults.StandardUserDefaults.SetValueForKey(data, new NSString(DefaultsKey));
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LauncherUI] config save failed: " + ex.Message);
            }
        }

        // Minimal JSON writer — the Xamarin.iOS NSJsonSerialization binding here
        // has no Serialize(NSObject) overload, and every consumer of the
        // "CelesteLauncherConfig" blob parses it as JSON (Swift JSONDecoder,
        // LauncherSettings.cs, native NSJSONSerialization).
        private static string JsonEncode(NSObject v)
        {
            NSNumber n = v as NSNumber;
            if (n != null)
            {
                string t = n.ObjCType;
                if (t == "c" || t == "B")
                {
                    return n.BoolValue ? "true" : "false";
                }
                return n.StringValue;
            }
            NSString s = v as NSString;
            if (s != null)
            {
                return JsonString(s.ToString());
            }
            NSDictionary dict = v as NSDictionary;
            if (dict != null)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append('{');
                bool first = true;
                foreach (NSObject k in dict.Keys)
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append(JsonString(k.ToString()));
                    sb.Append(':');
                    sb.Append(JsonEncode(dict[k]));
                }
                sb.Append('}');
                return sb.ToString();
            }
            NSArray arr = v as NSArray;
            if (arr != null)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append('[');
                bool first = true;
                foreach (NSObject item in arr)
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append(JsonEncode(item));
                }
                sb.Append(']');
                return sb.ToString();
            }
            return "null";
        }

        private static string JsonString(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"')
                {
                    sb.Append("\\\"");
                }
                else if (c == '\\')
                {
                    sb.Append("\\\\");
                }
                else if (c == '\n')
                {
                    sb.Append("\\n");
                }
                else if (c == '\r')
                {
                    sb.Append("\\r");
                }
                else if (c == '\t')
                {
                    sb.Append("\\t");
                }
                else if (c < 0x20)
                {
                    sb.Append(string.Format("\\u{0:x4}", (int)c));
                }
                else
                {
                    sb.Append(c);
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        internal static bool GetBool(NSDictionary cfg, string key, bool def)
        {
            NSNumber n = cfg[new NSString(key)] as NSNumber;
            return n != null ? n.BoolValue : def;
        }

        internal static float GetFloat(NSDictionary cfg, string key, float def)
        {
            NSNumber n = cfg[new NSString(key)] as NSNumber;
            return n != null ? n.FloatValue : def;
        }

        internal static string GetString(NSDictionary cfg, string key, string def)
        {
            NSString s = cfg[new NSString(key)] as NSString;
            return s != null ? s.ToString() : def;
        }

        internal static void SetNum(NSMutableDictionary cfg, string key, double v)
        {
            cfg[new NSString(key)] = NSNumber.FromDouble(v);
        }

        internal static void SetBool(NSMutableDictionary cfg, string key, bool v)
        {
            cfg[new NSString(key)] = v ? NSNumber.FromBoolean(true) : NSNumber.FromBoolean(false);
        }

        internal static void SetStr(NSMutableDictionary cfg, string key, string v)
        {
            cfg[new NSString(key)] = new NSString(v);
        }

        internal static void Haptic()
        {
            UIImpactFeedbackGenerator g = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Light);
            g.Prepare();
            g.ImpactOccurred();
        }
    }

    /// <summary>
    /// Dark launcher chrome: left rail (Play / What's New / Settings / About)
    /// + content. Frame-based layout, safe-area aware, landscape-first.
    /// </summary>
    internal class LauncherViewController : UIViewController
    {
        private readonly Action<NSMutableDictionary> _onLaunch;
        private readonly NSMutableDictionary _cfg;

        private UIView _rail;
        private UIButton[] _railButtons;
        private UIView _content;
        private UIView[] _pages;
        private CAGradientLayer _gradient;

        public LauncherViewController(Action<NSMutableDictionary> onLaunch, NSMutableDictionary cfg)
        {
            _onLaunch = onLaunch;
            _cfg = cfg;
        }

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            View.BackgroundColor = UIColor.Black;

            _gradient = new CAGradientLayer();
            _gradient.Colors = new CGColor[]
            {
                UIColor.FromRGB((nfloat)0.06, (nfloat)0.05, (nfloat)0.16).CGColor,
                UIColor.FromRGB((nfloat)0.19, (nfloat)0.17, (nfloat)0.39).CGColor,
                UIColor.FromRGB((nfloat)0.14, (nfloat)0.14, (nfloat)0.24).CGColor
            };
            View.Layer.InsertSublayer(_gradient, 0);

            BuildRail();
            _content = new UIView();
            _content.BackgroundColor = UIColor.Clear;
            View.AddSubview(_content);

            _pages = new UIView[]
            {
                BuildPlayPage(),
                BuildTextPage(WhatsNewText()),
                BuildSettingsPage(),
                BuildTextPage(AboutText())
            };
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Hidden = i != 0;
                _content.AddSubview(_pages[i]);
            }
            SelectTab(0);
        }

        public override void ViewWillLayoutSubviews()
        {
            base.ViewWillLayoutSubviews();
            if (_gradient != null)
            {
                _gradient.Frame = View.Bounds;
            }
            UIEdgeInsets sa = View.SafeAreaInsets;
            nfloat railW = 96;
            _rail.Frame = new CGRect(sa.Left, sa.Top, railW, View.Bounds.Height - sa.Top - sa.Bottom);
            _content.Frame = new CGRect(sa.Left + railW + 8, sa.Top,
                View.Bounds.Width - sa.Left - railW - sa.Right - 8,
                View.Bounds.Height - sa.Top - sa.Bottom);
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Frame = _content.Bounds;
            }
            LayoutRailButtons();
            LayoutPages();
        }

        // ---------- rail ----------

        private void BuildRail()
        {
            _rail = new UIView();
            _rail.BackgroundColor = UIColor.FromRGBA((nfloat)0, (nfloat)0, (nfloat)0, (nfloat)0.25);
            View.AddSubview(_rail);

            UILabel logo = new UILabel();
            logo.Text = "CELESTE";
            logo.Font = UIFont.BoldSystemFontOfSize(15);
            logo.TextColor = UIColor.FromRGBA((nfloat)1.0, (nfloat)0.52, (nfloat)0.63, (nfloat)1);
            logo.Tag = 100;
            _rail.AddSubview(logo);

            UILabel sub = new UILabel();
            sub.Text = "launcher";
            sub.Font = UIFont.SystemFontOfSize(10);
            sub.TextColor = UIColor.FromRGBA((nfloat)1, (nfloat)1, (nfloat)1, (nfloat)0.45);
            sub.Tag = 101;
            _rail.AddSubview(sub);

            string[] titles = { "Play", "What's New", "Settings", "About" };
            _railButtons = new UIButton[titles.Length];
            for (int i = 0; i < titles.Length; i++)
            {
                UIButton b = UIButton.FromType(UIButtonType.Custom);
                int index = i;
                b.SetTitle(titles[i], UIControlState.Normal);
                b.TitleLabel.Font = UIFont.SystemFontOfSize(13, UIFontWeight.Semibold);
                b.TouchUpInside += (s, e) => { LauncherUI.Haptic(); SelectTab(index); };
                b.Tag = 200 + i;
                _rail.AddSubview(b);
                _railButtons[i] = b;
            }

            UILabel ver = new UILabel();
            ver.Text = "v" + LauncherUI.GetString(_cfg, "appVersion", "1.0.0") +
                       " b" + LauncherUI.GetFloat(_cfg, "buildNumber", 42).ToString("0");
            ver.Font = UIFont.SystemFontOfSize(9);
            ver.TextColor = UIColor.FromRGBA((nfloat)1, (nfloat)1, (nfloat)1, (nfloat)0.35);
            ver.Tag = 102;
            _rail.AddSubview(ver);
        }

        private void LayoutRailButtons()
        {
            UILabel logo = (UILabel)_rail.ViewWithTag(100);
            UILabel sub = (UILabel)_rail.ViewWithTag(101);
            UILabel ver = (UILabel)_rail.ViewWithTag(102);
            nfloat w = _rail.Bounds.Width;
            logo.Frame = new CGRect(12, 14, w - 24, 20);
            sub.Frame = new CGRect(12, 33, w - 24, 14);

            nfloat y = 56;
            for (int i = 0; i < _railButtons.Length; i++)
            {
                UIButton b = _railButtons[i];
                bool sel = b.Tag - 200 == _selectedTab;
                b.Frame = new CGRect(8, y, w - 16, 40);
                b.Layer.CornerRadius = 10;
                b.Layer.BorderWidth = sel ? 1.5f : 0;
                b.Layer.BorderColor = UIColor.White.ColorWithAlpha((nfloat)0.5).CGColor;
                b.BackgroundColor = sel
                    ? UIColor.White.ColorWithAlpha((nfloat)0.15)
                    : UIColor.Clear;
                b.SetTitleColor(sel ? UIColor.White : UIColor.White.ColorWithAlpha((nfloat)0.65), UIControlState.Normal);
                y += 46;
            }
            ver.Frame = new CGRect(12, _rail.Bounds.Height - 22, w - 24, 14);
        }

        private int _selectedTab;

        private void SelectTab(int index)
        {
            _selectedTab = index;
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Hidden = i != index;
            }
            LayoutRailButtons();
        }

        // ---------- Play page ----------

        private UIView BuildPlayPage()
        {
            UIView page = new UIView();
            page.BackgroundColor = UIColor.Clear;

            UILabel title = new UILabel();
            title.Text = "CELESTE";
            title.Font = UIFont.BoldSystemFontOfSize(42);
            title.TextColor = UIColor.White;
            title.Tag = 300;
            page.AddSubview(title);

            UILabel sub = new UILabel();
            sub.Text = "unofficial iOS port — FNA + Metal";
            sub.Font = UIFont.SystemFontOfSize(13);
            sub.TextColor = UIColor.White.ColorWithAlpha((nfloat)0.6);
            sub.Tag = 301;
            page.AddSubview(sub);

            UIButton launch = UIButton.FromType(UIButtonType.Custom);
            launch.SetTitle("LAUNCH", UIControlState.Normal);
            launch.TitleLabel.Font = UIFont.SystemFontOfSize(24, UIFontWeight.Black);
            launch.BackgroundColor = UIColor.FromRGBA((nfloat)1.0, (nfloat)0.52, (nfloat)0.63, (nfloat)0.92);
            launch.Layer.CornerRadius = 18;
            launch.Layer.BorderWidth = 2;
            launch.Layer.BorderColor = UIColor.White.ColorWithAlpha((nfloat)0.7).CGColor;
            launch.Tag = 302;
            launch.TouchDown += (s, e) =>
                launch.BackgroundColor = UIColor.FromRGBA((nfloat)1, (nfloat)1, (nfloat)1, (nfloat)0.95);
            launch.TouchUpInside += (s, e) =>
            {
                launch.BackgroundColor = UIColor.FromRGBA((nfloat)1.0, (nfloat)0.52, (nfloat)0.63, (nfloat)0.92);
                _onLaunch(_cfg);
            };
            launch.TouchUpOutside += (s, e) =>
                launch.BackgroundColor = UIColor.FromRGBA((nfloat)1.0, (nfloat)0.52, (nfloat)0.63, (nfloat)0.92);
            page.AddSubview(launch);

            UILabel info = new UILabel();
            info.Tag = 303;
            info.Font = UIFont.SystemFontOfSize(12);
            info.TextColor = UIColor.White.ColorWithAlpha((nfloat)0.75);
            info.TextAlignment = UITextAlignment.Right;
            info.Lines = 2;
            info.Text = InfoLine();
            page.AddSubview(info);

            return page;
        }

        private string InfoLine()
        {
            float fps = LauncherUI.GetFloat(_cfg, "fpsCap", 60);
            float scale = LauncherUI.GetFloat(_cfg, "resolutionScale", 1.0f);
            float op = LauncherUI.GetFloat(_cfg, "overlayOpacity", 0.35f);
            bool overlay = LauncherUI.GetBool(_cfg, "showOverlay", true);
            return (fps < 0 ? "Unlimited FPS" : fps.ToString("0") + " FPS") +
                   " · " + (int)(scale * 100) + "% · Overlay: " +
                   (overlay ? (int)(op * 100) + "%" : "off");
        }

        // ---------- settings page ----------

        private UIView BuildSettingsPage()
        {
            UIScrollView scroll = new UIScrollView();
            scroll.BackgroundColor = UIColor.Clear;
            scroll.Tag = 400;

            nfloat y = 8;
            AddHeader(scroll, "Performance", ref y);
            AddSegmentRow(scroll, "FPS lock", new[] { "30", "60", "120", "Unl" }, "fpsCap",
                v => v < 0 ? 3 : (v == 30 ? 0 : (v == 60 ? 1 : 2)),
                i => i == 3 ? -1 : (i == 0 ? 30 : (i == 1 ? 60 : 120)), ref y);
            AddSwitchRow(scroll, "VSync", "vsync", true, ref y);
            AddSwitchRow(scroll, "Show FPS counter", "showFPSCounter", false, ref y);

            AddHeader(scroll, "Display", ref y);
            AddSliderRow(scroll, "Resolution", "resolutionScale", 0.5f, 1.0f, 1.0f, "{0:P0}", ref y);
            AddSegmentRow(scroll, "Filter", new[] { "Pixel", "Smooth" }, "filterMode",
                v => LauncherUI.GetString(_cfg, "filterMode", "Pixel-perfect") == "Smooth" ? 1 : 0,
                i => i == 1 ? "Smooth" : "Pixel-perfect", ref y, true);
            AddSegmentRow(scroll, "Fit", new[] { "Fit", "Fill", "Integer" }, "fitMode",
                v => LauncherUI.GetString(_cfg, "fitMode", "Fit") == "Fill" ? 1 :
                     (LauncherUI.GetString(_cfg, "fitMode", "Fit") == "Integer scale" ? 2 : 0),
                i => i == 1 ? "Fill" : (i == 2 ? "Integer scale" : "Fit"), ref y, true);

            AddHeader(scroll, "On-screen controller", ref y);
            AddSwitchRow(scroll, "Show overlay", "showOverlay", true, ref y);
            AddSliderRow(scroll, "Overlay opacity", "overlayOpacity", 0.1f, 1.0f, 0.35f, "{0:P0}", ref y);
            AddSliderRow(scroll, "Overlay size", "overlayScale", 0.5f, 1.5f, 1.0f, "{0:F2}x", ref y);
            AddPresetRow(scroll, ref y);
            AddSwitchRow(scroll, "Launcher at startup", "showLauncher", true, ref y);

            AddHeader(scroll, "Audio", ref y);
            AddSliderRow(scroll, "Master", "masterVolume", 0.0f, 1.0f, 1.0f, "{0:P0}", ref y);
            AddSliderRow(scroll, "Music", "musicVolume", 0.0f, 1.0f, 0.8f, "{0:P0}", ref y);
            AddSliderRow(scroll, "SFX", "sfxVolume", 0.0f, 1.0f, 1.0f, "{0:P0}", ref y);

            AddHeader(scroll, "Data", ref y);
            UIButton reset = MakeButton("Reset all settings");
            reset.TouchUpInside += (s, e) =>
            {
                LauncherUI.Haptic();
                string[] overlayKeys = { "overlayOpacity", "overlayScale", "layoutPreset",
                    "positions", "elementSizes", "elementOpacity", "customPresets",
                    "fpsCap", "vsync", "showFPSCounter", "resolutionScale",
                    "filterMode", "fitMode", "masterVolume", "musicVolume", "sfxVolume" };
                foreach (string k in overlayKeys)
                {
                    _cfg.Remove(new NSString(k));
                }
                LauncherUI.SaveConfig(_cfg);
                RefreshControls();
            };
            reset.Frame = new CGRect(16, y, 220, 40);
            scroll.AddSubview(reset);
            y += 52;

            scroll.ContentSize = new CGSize(700, y);
            return scroll;
        }

        private void AddPresetRow(UIScrollView scroll, ref nfloat y)
        {
            UILabel label = MakeLabel("Preset");
            label.Frame = new CGRect(16, y + 8, 150, 30);
            scroll.AddSubview(label);

            UISegmentedControl seg = new UISegmentedControl(new object[] { "Default", "Left-hand", "Compact", "Custom" });
            seg.Frame = new CGRect(180, y + 4, 300, 34);
            string preset = LauncherUI.GetString(_cfg, "layoutPreset", "Default");
            seg.SelectedSegment = preset == "Left-handed" ? 1 :
                (preset == "Compact" ? 2 : (preset == "Custom" ? 3 : 0));
            seg.ValueChanged += (s, e) =>
            {
                LauncherUI.Haptic();
                ApplyPreset((int)seg.SelectedSegment);
            };
            scroll.AddSubview(seg);
            y += 48;

            UIButton edit = MakeButton("EDIT OVERLAY");
            edit.Frame = new CGRect(16, y, 464, 44);
            edit.BackgroundColor = UIColor.FromRGBA(0.37f, 0.92f, 0.83f, 0.9f);
            edit.SetTitleColor(UIColor.Black, UIControlState.Normal);
            edit.TouchUpInside += (s, e) =>
            {
                OverlayEditorLauncher.Present(_cfg, RefreshControls);
            };
            scroll.AddSubview(edit);
            y += 56;
        }

        private void ApplyPreset(int index)
        {
            if (index == 3) // Custom: last layout saved from the overlay editor
            {
                NSDictionary presets = _cfg[new NSString("customPresets")] as NSDictionary;
                NSDictionary custom = presets != null ? presets[new NSString("Custom")] as NSDictionary : null;
                if (custom != null)
                {
                    string[] keys = { "positions", "elementSizes", "elementOpacity", "elementEnabled", "overlayScale" };
                    foreach (string k in keys)
                    {
                        NSObject v = custom[new NSString(k)];
                        if (v != null)
                        {
                            _cfg[new NSString(k)] = v;
                        }
                    }
                }
                LauncherUI.SetStr(_cfg, "layoutPreset", "Custom");
            }
            else if (index == 2) // Compact
            {
                LauncherUI.SetNum(_cfg, "overlayScale", 0.8);
                LauncherUI.SetStr(_cfg, "layoutPreset", "Compact");
            }
            else if (index == 1) // Left-handed (mirrors OverlayGeometry.presetLayout)
            {
                NSMutableDictionary pos = new NSMutableDictionary();
                pos[new NSString("stick")] = Point(0.90, 0.62);
                pos[new NSString("abxy")] = Point(0.10, 0.62);
                pos[new NSString("lt")] = Point(0.88, 0.10);
                pos[new NSString("rt")] = Point(0.12, 0.10);
                _cfg[new NSString("positions")] = pos;
                LauncherUI.SetStr(_cfg, "layoutPreset", "Left-handed");
            }
            else // Default
            {
                string[] keys = { "positions", "elementSizes", "elementOpacity", "elementEnabled" };
                foreach (string k in keys)
                {
                    _cfg.Remove(new NSString(k));
                }
                LauncherUI.SetNum(_cfg, "overlayScale", 1.0);
                LauncherUI.SetStr(_cfg, "layoutPreset", "Default");
            }
            LauncherUI.SaveConfig(_cfg);
        }

        private static NSDictionary Point(double x, double y)
        {
            return new NSDictionary(
                new NSString("x"), NSNumber.FromDouble(x),
                new NSString("y"), NSNumber.FromDouble(y));
        }

        // ---------- text pages ----------

        private UIView BuildTextPage(string text)
        {
            UIView page = new UIView();
            UITextView tv = new UITextView(new CGRect(0, 8, 660, 300));
            tv.Text = text;
            tv.Editable = false;
            tv.ScrollEnabled = true;
            tv.BackgroundColor = UIColor.Clear;
            tv.TextColor = UIColor.White.ColorWithAlpha((nfloat)0.85);
            tv.Font = UIFont.SystemFontOfSize(13);
            tv.Tag = 500;
            page.AddSubview(tv);
            return page;
        }

        private string WhatsNewText()
        {
            return "v1.1.0 — Virtual gamepad + launcher (14 Dec 2026)\n" +
                   "  • Overlay is a real SDL game controller (remappable)\n" +
                   "  • Launcher with settings for FPS, overlay, audio\n" +
                   "  • Multi-touch: move + jump simultaneously\n\n" +
                   "v1.0.2 — Build pipeline fixes (13 Dec 2026)\n" +
                   "  • Xamarin.iOS installed in CI, FNA cache removed\n\n" +
                   "v1.0.0 — Initial iOS port (12 Dec 2026)\n" +
                   "  • Celeste boots on iPhone via FNA3D + Metal\n\n" +
                   "Known issues:\n" +
                   "  • 120 FPS requires a ProMotion display.\n" +
                   "  • Layout drag editor comes to the in-app launcher later —\n" +
                   "    presets (Default / Left-handed / Compact) are available now.";
        }

        private string AboutText()
        {
            return "Celeste iOS — unofficial port\n" +
                   "Version v" + LauncherUI.GetString(_cfg, "appVersion", "1.0.0") +
                   " build " + LauncherUI.GetFloat(_cfg, "buildNumber", 42).ToString("0") + "\n" +
                   "Engine: FNA · FNA3D (Metal) · SDL2 (patched)\n\n" +
                   "Celeste © Maddy Makes Games & Noel Berry\n" +
                   "(Extremely OK Games). Buy the game at celestegame.com.\n\n" +
                   "This port is unofficial and for personal use only.\n" +
                   "FNA by Ethan Lee (flibitijibibo), MIT.\n" +
                   "Build repo: github.com/datcao2011/celeste-ios-build";
        }

        // ---------- row factories ----------

        private UILabel MakeLabel(string text)
        {
            UILabel l = new UILabel();
            l.Text = text;
            l.Font = UIFont.SystemFontOfSize(14, UIFontWeight.Semibold);
            l.TextColor = UIColor.White.ColorWithAlpha((nfloat)0.85);
            return l;
        }

        private UIButton MakeButton(string text)
        {
            UIButton b = UIButton.FromType(UIButtonType.Custom);
            b.SetTitle(text, UIControlState.Normal);
            b.TitleLabel.Font = UIFont.SystemFontOfSize(13, UIFontWeight.Semibold);
            b.SetTitleColor(UIColor.White, UIControlState.Normal);
            b.BackgroundColor = UIColor.White.ColorWithAlpha((nfloat)0.14);
            b.Layer.CornerRadius = 14;
            b.Layer.BorderWidth = 1;
            b.Layer.BorderColor = UIColor.White.ColorWithAlpha((nfloat)0.3).CGColor;
            return b;
        }

        private void AddHeader(UIScrollView scroll, string text, ref nfloat y)
        {
            UILabel h = new UILabel();
            h.Text = text.ToUpperInvariant();
            h.Font = UIFont.BoldSystemFontOfSize(11);
            h.TextColor = UIColor.White.ColorWithAlpha((nfloat)0.5);
            h.Frame = new CGRect(16, y, 400, 20);
            scroll.AddSubview(h);
            y += 26;
        }

        private void AddSwitchRow(UIScrollView scroll, string title, string key, bool def, ref nfloat y)
        {
            UILabel label = MakeLabel(title);
            label.Frame = new CGRect(16, y + 8, 260, 30);
            scroll.AddSubview(label);

            UISwitch sw = new UISwitch();
            sw.Frame = new CGRect(300, y + 5, 51, 31);
            sw.On = LauncherUI.GetBool(_cfg, key, def);
            sw.ValueChanged += (s, e) =>
            {
                LauncherUI.Haptic();
                LauncherUI.SetBool(_cfg, key, sw.On);
                LauncherUI.SaveConfig(_cfg);
            };
            scroll.AddSubview(sw);
            y += 44;
        }

        private void AddSliderRow(UIScrollView scroll, string title, string key,
            float min, float max, float def, string format, ref nfloat y)
        {
            UILabel label = MakeLabel(title);
            label.Frame = new CGRect(16, y + 8, 170, 30);
            scroll.AddSubview(label);

            UILabel value = new UILabel();
            value.Frame = new CGRect(196, y + 8, 80, 30);
            value.Font = UIFont.SystemFontOfSize(12);
            value.TextColor = UIColor.White.ColorWithAlpha((nfloat)0.6);
            scroll.AddSubview(value);

            UISlider slider = new UISlider();
            slider.Frame = new CGRect(290, y + 8, 300, 30);
            slider.MinValue = min;
            slider.MaxValue = max;
            slider.Value = LauncherUI.GetFloat(_cfg, key, def);
            slider.TintColor = UIColor.White;
            Action update = () => { value.Text = string.Format(format, (double)slider.Value); };
            update();
            slider.ValueChanged += (s, e) =>
            {
                LauncherUI.SetNum(_cfg, key, slider.Value);
                LauncherUI.SaveConfig(_cfg);
                update();
            };
            scroll.AddSubview(slider);
            y += 44;
        }

        private void AddSegmentRow(UIScrollView scroll, string title, string[] options, string key,
            Func<float, int> toIndex, Func<int, object> toValue, ref nfloat y, bool isString = false)
        {
            UILabel label = MakeLabel(title);
            label.Frame = new CGRect(16, y + 8, 170, 30);
            scroll.AddSubview(label);

            UISegmentedControl seg = new UISegmentedControl(options);
            seg.Frame = new CGRect(196, y + 4, 320, 34);
            float current = isString ? 0 : LauncherUI.GetFloat(_cfg, key, float.NaN);
            seg.SelectedSegment = (nint)Math.Max(0, toIndex(current));
            seg.ValueChanged += (s, e) =>
            {
                LauncherUI.Haptic();
                object v = toValue((int)seg.SelectedSegment);
                if (v is string)
                {
                    LauncherUI.SetStr(_cfg, key, (string)v);
                }
                else
                {
                    LauncherUI.SetNum(_cfg, key, Convert.ToDouble(v));
                }
                LauncherUI.SaveConfig(_cfg);
            };
            scroll.AddSubview(seg);
            y += 48;
        }

        // refresh controls after a reset (rebuild pages: simplest correct path)
        private void RefreshControls()
        {
            foreach (UIView v in _pages)
            {
                v.RemoveFromSuperview();
            }
            _pages = new UIView[]
            {
                BuildPlayPage(),
                BuildTextPage(WhatsNewText()),
                BuildSettingsPage(),
                BuildTextPage(AboutText())
            };
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Hidden = i != _selectedTab;
                _content.AddSubview(_pages[i]);
            }
            ViewWillLayoutSubviews();
        }

        private void LayoutPages()
        {
            foreach (UIView page in _pages)
            {
                nfloat w = page.Bounds.Width;
                nfloat h = page.Bounds.Height;
                UILabel title = (UILabel)page.ViewWithTag(300);
                if (title != null)
                {
                    UILabel sub = (UILabel)page.ViewWithTag(301);
                    UIButton launch = (UIButton)page.ViewWithTag(302);
                    UILabel info = (UILabel)page.ViewWithTag(303);
                    title.Frame = new CGRect(24, h * 0.5 - 60, w * 0.5, 56);
                    sub.Frame = new CGRect(24, h * 0.5 - 4, w * 0.5, 20);
                    launch.Frame = new CGRect(w - 300, h * 0.5 - 70, 250, 64);
                    info.Frame = new CGRect(w - 340, h * 0.5 + 8, 320, 44);
                    continue;
                }
                UITextView tv = (UITextView)page.ViewWithTag(500);
                if (tv != null)
                {
                    tv.Frame = new CGRect(8, 4, Math.Max(560, w - 24), Math.Max(220, h - 16));
                }
            }
        }
    }
}
