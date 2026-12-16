using System;
using System.Collections.Generic;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using UIKit;

namespace celestemeow
{
    /// <summary>
    /// Full-screen overlay layout editor (C# port of OverlayEditorView.swift):
    /// drag each control inside a canvas that represents the screen, resize
    /// with pinch or the Size slider, set per-element Opacity and Visible,
    /// snap to a 1/20 grid. Save writes positions/elementSizes/elementOpacity/
    /// elementEnabled + layoutPreset="Custom" into the shared
    /// "CelesteLauncherConfig" blob — same geometry the native overlay applies
    /// (normalized 0..1 safe-rect coords = element CENTER, clamped fully
    /// inside; effectiveSize = baseSize * overlayScale * elementSizes[e]).
    /// </summary>
    internal static class OverlayEditorLauncher
    {
        private static UIWindow _window;

        public static void Present(NSMutableDictionary cfg, Action onDone)
        {
            UIWindow window = CreateTopWindow();
            window.RootViewController = new OverlayEditorController(cfg, delegate
            {
                window.Hidden = true;
                window.RootViewController = null;
                if (_window == window)
                {
                    _window = null;
                }
                if (onDone != null)
                {
                    onDone();
                }
            });
            _window = window;
            window.MakeKeyAndVisible();
        }

        private static UIWindow CreateTopWindow()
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
            window.WindowLevel = UIWindowLevel.Alert + 1.0f;
            return window;
        }
    }

    internal class OverlayEditorController : UIViewController
    {
        private static readonly string[] ElementKeys = { "stick", "abxy", "lt", "rt", "menu", "enter" };
        private static readonly string[] ElementLabels = { "Stick", "A B X Y", "LT", "RT", "Menu", "Enter" };
        private const float VirtualW = 667f;
        private const float VirtualH = 375f;

        private readonly NSMutableDictionary _cfg;
        private Action _onDone;

        // Draft state (local until Save).
        private readonly Dictionary<string, CGPoint> _pos = new Dictionary<string, CGPoint>();
        private readonly Dictionary<string, float> _size = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _opacity = new Dictionary<string, float>();
        private readonly Dictionary<string, bool> _enabled = new Dictionary<string, bool>();
        private readonly float _overlayScale;

        private string _selected = "stick";
        private bool _snap = true;

        private UIView _canvas;
        private readonly Dictionary<string, UIView> _ghosts = new Dictionary<string, UIView>();
        private UISlider _sizeSlider;
        private UISlider _opacitySlider;
        private UISwitch _visibleSwitch;
        private UIButton _snapButton;
        private UIButton _resetButton;
        private UIButton _cancelButton;
        private UIButton _saveButton;
        private UIScrollView _chipsScroll;
        private readonly List<UIButton> _chips = new List<UIButton>();
        private CAShapeLayer _grid;

        private CGPoint _panStartNorm;
        private nfloat _pinchStartSize = 1.0f;

        public OverlayEditorController(NSMutableDictionary cfg, Action onDone)
        {
            _cfg = cfg;
            _onDone = onDone;
            _overlayScale = LauncherUI.GetFloat(cfg, "overlayScale", 1.0f);

            NSDictionary savedPos = cfg[new NSString("positions")] as NSDictionary;
            NSDictionary savedSize = cfg[new NSString("elementSizes")] as NSDictionary;
            NSDictionary savedOpacity = cfg[new NSString("elementOpacity")] as NSDictionary;
            NSDictionary savedEnabled = cfg[new NSString("elementEnabled")] as NSDictionary;

            foreach (string key in ElementKeys)
            {
                NSString k = new NSString(key);
                CGPoint p = DefaultPos(key);
                if (savedPos != null)
                {
                    NSDictionary pd = savedPos[k] as NSDictionary;
                    if (pd != null)
                    {
                        NSNumber x = pd[new NSString("x")] as NSNumber;
                        NSNumber y = pd[new NSString("y")] as NSNumber;
                        if (x != null && y != null)
                        {
                            p = new CGPoint(x.DoubleValue, y.DoubleValue);
                        }
                    }
                }
                _pos[key] = p;

                NSNumber savedN = savedSize != null ? savedSize[k] as NSNumber : null;
                _size[key] = savedN != null ? (float)savedN.DoubleValue : 1.0f;
                NSNumber savedO = savedOpacity != null ? savedOpacity[k] as NSNumber : null;
                _opacity[key] = savedO != null
                    ? (float)savedO.DoubleValue
                    : LauncherUI.GetFloat(cfg, "overlayOpacity", 0.35f);
                NSNumber savedE = savedEnabled != null ? savedEnabled[k] as NSNumber : null;
                _enabled[key] = savedE == null || savedE.BoolValue;
            }
        }

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            View.BackgroundColor = UIColor.FromRGB(0.09f, 0.08f, 0.18f);

            BuildToolbar();
            BuildCanvas();
            BuildControls();
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            LayoutChrome();
            LayoutAll();
        }

        // ---------- construction ----------

        private void BuildToolbar()
        {
            UILabel title = new UILabel();
            title.Text = "Edit overlay";
            title.Font = UIFont.BoldSystemFontOfSize(17);
            title.TextColor = UIColor.White;
            title.Tag = 300;
            title.AdjustsFontSizeToFitWidth = true;
            title.MinimumFontSize = 11;
            View.AddSubview(title);

            _snapButton = MakeButton("Snap", delegate { _snap = !_snap; LayoutChrome(); LayoutAll(); });
            View.AddSubview(_snapButton);

            _resetButton = MakeButton("Reset", ConfirmReset);
            View.AddSubview(_resetButton);

            _cancelButton = MakeButton("Cancel", Dismiss);
            View.AddSubview(_cancelButton);

            _saveButton = MakeButton("Save", Save);
            View.AddSubview(_saveButton);
        }

        private void BuildCanvas()
        {
            _canvas = new UIView();
            _canvas.Layer.CornerRadius = 14;
            _canvas.Layer.BorderColor = UIColor.FromRGBA(1f, 1f, 1f, 0.25f).CGColor;
            _canvas.Layer.BorderWidth = 1;
            _canvas.ClipsToBounds = true;
            _canvas.BackgroundColor = UIColor.FromRGB(0.05f, 0.05f, 0.12f);
            View.AddSubview(_canvas);

            _grid = new CAShapeLayer();
            _grid.StrokeColor = UIColor.FromRGBA(1f, 1f, 1f, 0.09f).CGColor;
            _grid.LineWidth = 0.5f;
            _canvas.Layer.AddSublayer(_grid);

            foreach (string key in ElementKeys)
            {
                UIView ghost = BuildGhost(key);
                _ghosts[key] = ghost;
                _canvas.AddSubview(ghost);
            }
        }

        private UIView BuildGhost(string key)
        {
            UIView ghost = new UIView();
            ghost.Layer.CornerRadius = 10;
            ghost.UserInteractionEnabled = true;

            UILabel label = new UILabel();
            label.Tag = 100;
            label.TextAlignment = UITextAlignment.Center;
            label.Font = UIFont.BoldSystemFontOfSize(12);
            label.TextColor = UIColor.White;
            label.UserInteractionEnabled = false;
            ghost.AddSubview(label);

            if (key == "abxy")
            {
                string[] small = { "Y", "A", "X", "B" };
                foreach (string s in small)
                {
                    UIView b = new UIView();
                    b.Tag = 101;
                    b.Layer.CornerRadius = 8;
                    b.Layer.BorderWidth = 1;
                    b.Layer.BorderColor = UIColor.FromRGBA(1f, 1f, 1f, 0.5f).CGColor;
                    b.BackgroundColor = UIColor.FromRGBA(1f, 1f, 1f, 0.18f);
                    UILabel bl = new UILabel();
                    bl.Tag = 102;
                    bl.TextAlignment = UITextAlignment.Center;
                    bl.Font = UIFont.BoldSystemFontOfSize(11);
                    bl.TextColor = UIColor.White;
                    bl.Text = s;
                    bl.UserInteractionEnabled = false;
                    b.AddSubview(bl);
                    ghost.AddSubview(b);
                }
            }

            UIPanGestureRecognizer pan = new UIPanGestureRecognizer(delegate (UIPanGestureRecognizer g)
            {
                CGPoint t = g.TranslationInView(_canvas);
                if (g.State == UIGestureRecognizerState.Began)
                {
                    Select(key);
                    CGPoint n = _pos[key];
                    _panStartNorm = new CGPoint(n.X, n.Y);
                    return;
                }
                if (g.State == UIGestureRecognizerState.Changed || g.State == UIGestureRecognizerState.Ended)
                {
                    CGSize canvasSize = _canvas.Bounds.Size;
                    if (canvasSize.Width < 1 || canvasSize.Height < 1)
                    {
                        return;
                    }
                    double nx = _panStartNorm.X + t.X / canvasSize.Width;
                    double ny = _panStartNorm.Y + t.Y / canvasSize.Height;
                    if (_snap)
                    {
                        nx = Math.Round(nx * 20.0) / 20.0;
                        ny = Math.Round(ny * 20.0) / 20.0;
                    }
                    SetPos(key, new CGPoint(nx, ny));
                    if (g.State == UIGestureRecognizerState.Ended)
                    {
                        LauncherUI.Haptic();
                    }
                }
            });
            ghost.AddGestureRecognizer(pan);

            UITapGestureRecognizer tap = new UITapGestureRecognizer((UITapGestureRecognizer g) => Select(key));
            ghost.AddGestureRecognizer(tap);

            return ghost;
        }

        private void BuildControls()
        {
            _chipsScroll = new UIScrollView();
            _chipsScroll.ShowsHorizontalScrollIndicator = false;
            View.AddSubview(_chipsScroll);

            nfloat x = 12;
            for (int i = 0; i < ElementKeys.Length; i++)
            {
                string key = ElementKeys[i];
                UIButton chip = MakeButton(ElementLabels[i], delegate { Select(key); });
                chip.Frame = new CGRect(x, 6, Math.Max(64, ElementLabels[i].Length * 9 + 24), 32);
                _chipsScroll.AddSubview(chip);
                _chips.Add(chip);
                x += chip.Frame.Width + 8;
            }
            _chipsScroll.ContentSize = new CGSize(x, 44);

            UILabel sizeLabel = MakeMiniLabel("Size", 301);
            View.AddSubview(sizeLabel);

            _sizeSlider = new UISlider();
            _sizeSlider.MinValue = 0.4f;
            _sizeSlider.MaxValue = 2.0f;
            _sizeSlider.ValueChanged += delegate
            {
                _size[_selected] = _sizeSlider.Value;
                LayoutAll();
            };
            View.AddSubview(_sizeSlider);

            UILabel opLabel = MakeMiniLabel("Opacity", 302);
            View.AddSubview(opLabel);

            _opacitySlider = new UISlider();
            _opacitySlider.MinValue = 0.1f;
            _opacitySlider.MaxValue = 1.0f;
            _opacitySlider.ValueChanged += delegate
            {
                _opacity[_selected] = _opacitySlider.Value;
                LayoutAll();
            };
            View.AddSubview(_opacitySlider);

            UILabel visLabel = MakeMiniLabel("Visible", 303);
            View.AddSubview(visLabel);

            _visibleSwitch = new UISwitch();
            _visibleSwitch.ValueChanged += delegate
            {
                _enabled[_selected] = _visibleSwitch.On;
                LayoutAll();
            };
            View.AddSubview(_visibleSwitch);

            UIPinchGestureRecognizer pinch = new UIPinchGestureRecognizer(delegate (UIPinchGestureRecognizer g)
            {
                if (g.State == UIGestureRecognizerState.Began)
                {
                    _pinchStartSize = (nfloat)_size[_selected];
                    Select(_selected);
                }
                if (g.State == UIGestureRecognizerState.Changed || g.State == UIGestureRecognizerState.Ended)
                {
                    float s = (float)(_pinchStartSize * g.Scale);
                    _size[_selected] = Math.Min(2.0f, Math.Max(0.4f, s));
                    if (g.State == UIGestureRecognizerState.Ended)
                    {
                        LauncherUI.Haptic();
                    }
                    LayoutAll();
                }
            });
            View.AddGestureRecognizer(pinch);
        }

        // ---------- chrome layout ----------

        private void LayoutChrome()
        {
            nfloat w = View.Bounds.Width;
            nfloat safeL = View.SafeAreaInsets.Left;
            nfloat safeR = View.SafeAreaInsets.Right;

            // Toolbar row: y 10..46 (title + action buttons). Respect the
            // leading/trailing safe-area insets (notch side in landscape).
            UILabel title = (UILabel)View.ViewWithTag(300);
            if (title != null)
            {
                title.Frame = new CGRect(16 + safeL, 10, Math.Max(120, w - safeL - safeR - 360), 36);
            }
            _snapButton.Frame = new CGRect(w - safeR - 330, 10, 74, 36);
            _resetButton.Frame = new CGRect(w - safeR - 250, 10, 74, 36);
            _cancelButton.Frame = new CGRect(w - safeR - 170, 10, 74, 36);
            _saveButton.Frame = new CGRect(w - safeR - 90, 10, 74, 36);
            _snapButton.BackgroundColor = _snap ? UIColor.White : UIColor.FromRGBA(1f, 1f, 1f, 0.12f);
            _snapButton.SetTitleColor(_snap ? UIColor.Black : UIColor.White, UIControlState.Normal);

            // Element chips live in their OWN row BELOW the toolbar
            // (y 52..96). They must never overlap the toolbar buttons: this
            // scroll used to sit at y=0 on top of them, swallowing every
            // touch aimed at Snap/Reset/Cancel/Save.
            _chipsScroll.Frame = new CGRect(0, 52, w, 44);
            _chipsScroll.ContentInset = new UIEdgeInsets(0, safeL, 0, safeR);

            UILabel sizeLabel = (UILabel)View.ViewWithTag(301);
            UILabel opLabel = (UILabel)View.ViewWithTag(302);
            UILabel visLabel = (UILabel)View.ViewWithTag(303);
            nfloat rowY = h() - 92;
            if (sizeLabel != null)
            {
                sizeLabel.Frame = new CGRect(16, rowY, 110, 18);
            }
            if (opLabel != null)
            {
                opLabel.Frame = new CGRect(16, rowY + 34, 110, 18);
            }
            if (visLabel != null)
            {
                visLabel.Frame = new CGRect(w - 250, rowY, 80, 18);
            }
            _sizeSlider.Frame = new CGRect(140, rowY - 4, w / 2 - 160, 30);
            _opacitySlider.Frame = new CGRect(140, rowY + 30, w / 2 - 160, 30);
            _visibleSwitch.Frame = new CGRect(w - 165, rowY - 6, 51, 31);
        }

        private nfloat h()
        {
            return View.Bounds.Height;
        }

        private UILabel MakeMiniLabel(string text, int tag)
        {
            UILabel l = new UILabel();
            l.Tag = tag;
            l.Font = UIFont.SystemFontOfSize(11);
            l.TextColor = UIColor.FromRGBA(1f, 1f, 1f, 0.6f);
            l.Text = text;
            return l;
        }

        // ---------- element layout / rendering ----------

        private void LayoutAll()
        {
            if (_canvas == null)
            {
                return;
            }
            nfloat w = View.Bounds.Width;
            nfloat hh = View.Bounds.Height;

            // Canvas starts below the chips row (toolbar 46 + chips 44 + gap).
            _canvas.Frame = new CGRect(16 + View.SafeAreaInsets.Left, 104,
                w - View.SafeAreaInsets.Left - View.SafeAreaInsets.Right - 32, hh - 104 - 100);
            UpdateGrid();

            nfloat cw = _canvas.Bounds.Width;
            nfloat ch = _canvas.Bounds.Height;
            if (cw < 1 || ch < 1)
            {
                return;
            }

            foreach (string key in ElementKeys)
            {
                CGSize eff = EffectiveSize(key, cw, ch);
                UIView ghost = _ghosts[key];
                nfloat gw = (nfloat)eff.Width;
                nfloat gh = (nfloat)eff.Height;
                ghost.Frame = new CGRect(0, 0, gw, gh);

                bool isSel = _selected == key;
                bool isOn = _enabled[key];
                bool overlap = Overlaps(key, cw, ch);

                ghost.Alpha = (nfloat)(_opacity[key] * (isOn ? 1.0 : 0.18));
                ghost.Layer.BorderColor = isSel
                    ? (overlap ? UIColor.Red.CGColor : UIColor.FromRGB(0.37f, 0.92f, 0.83f).CGColor)
                    : UIColor.FromRGBA(1f, 1f, 1f, 0.25f).CGColor;
                ghost.Layer.BorderWidth = isSel ? 2 : 1.5f;
                ghost.Layer.CornerRadius = key == "stick" ? gw / 2 : 10;
                ghost.Layer.ShadowColor = (isSel && !overlap)
                    ? UIColor.FromRGB(0.37f, 0.92f, 0.83f).CGColor
                    : UIColor.Clear.CGColor;
                ghost.Layer.ShadowOpacity = (isSel && !overlap) ? 0.8f : 0f;
                ghost.Layer.ShadowRadius = 10;
                ghost.BackgroundColor = key == "stick"
                    ? UIColor.FromRGBA(1f, 1f, 1f, 0.12f)
                    : UIColor.FromRGBA(1f, 1f, 1f, 0.10f);

                UILabel label = (UILabel)ghost.ViewWithTag(100);
                if (label != null)
                {
                    label.Frame = new CGRect(0, 0, gw, gh);
                    string txt = key == "stick" ? "" : (key == "abxy" ? "" : key.ToUpper());
                    label.Text = txt;
                }
                if (key == "abxy")
                {
                    LayoutAbxy(ghost, cw, ch);
                }

                CGPoint c = GhostCenter(key, cw, ch);
                ghost.Center = new CGPoint((nfloat)(c.X * cw), (nfloat)(c.Y * ch));
            }

            for (int i = 0; i < _chips.Count; i++)
            {
                string key = ElementKeys[i];
                UIButton chip = _chips[i];
                chip.BackgroundColor = _selected == key ? UIColor.White : UIColor.FromRGBA(1f, 1f, 1f, 0.12f);
                chip.SetTitleColor(_selected == key ? UIColor.Black : UIColor.White, UIControlState.Normal);
            }

            _sizeSlider.Value = _size[_selected];
            _opacitySlider.Value = _opacity[_selected];
            _visibleSwitch.On = _enabled[_selected];
        }

        private void LayoutAbxy(UIView ghost, nfloat cw, nfloat ch)
        {
            float s = _overlayScale * _size["abxy"];
            float d = 52f * s;
            float gap = 32f * s;
            float o = (d + gap) * 0.5f;
            CGRect b = ghost.Bounds;
            nfloat bs = (nfloat)d;
            nfloat bo = (nfloat)o;
            nfloat cx = b.Width / 2, cy = b.Height / 2;
            // A bottom, Y top, X left, B right (matches native diamond)
            PlaceAbxyButton(ghost, 0, new CGPoint(cx, cy + bo), bs);
            PlaceAbxyButton(ghost, 1, new CGPoint(cx, cy - bo), bs);
            PlaceAbxyButton(ghost, 2, new CGPoint(cx - bo, cy), bs);
            PlaceAbxyButton(ghost, 3, new CGPoint(cx + bo, cy), bs);
        }

        private void PlaceAbxyButton(UIView ghost, int index, CGPoint center, nfloat size)
        {
            int i = 0;
            foreach (UIView sub in ghost.Subviews)
            {
                if (sub.Tag == 101)
                {
                    if (i == index)
                    {
                        sub.Frame = new CGRect(center.X - size / 2, center.Y - size / 2, size, size);
                        UILabel bl = (UILabel)sub.ViewWithTag(102);
                        if (bl != null)
                        {
                            bl.Frame = sub.Bounds;
                        }
                        return;
                    }
                    i++;
                }
            }
        }

        private void UpdateGrid()
        {
            if (_grid == null)
            {
                return;
            }
            _grid.Hidden = !_snap;
            if (!_snap)
            {
                return;
            }
            CGRect b = _canvas.Bounds;
            CGPath path = new CGPath();
            for (int i = 0; i <= 20; i++)
            {
                nfloat x = b.Width * i / 20f;
                path.MoveToPoint(new CGPoint(x, 0));
                path.AddLineToPoint(new CGPoint(x, b.Height));
                nfloat y = b.Height * i / 20f;
                path.MoveToPoint(new CGPoint(0, y));
                path.AddLineToPoint(new CGPoint(b.Width, y));
            }
            _grid.Path = path;
            path.Dispose();
            _grid.Frame = b;
        }

        // ---------- geometry (mirrors the native overlay formulas) ----------

        private static CGPoint DefaultPos(string key)
        {
            switch (key)
            {
                case "stick": return new CGPoint(0.10, 0.62);
                case "abxy": return new CGPoint(0.88, 0.62);
                case "lt": return new CGPoint(0.12, 0.10);
                case "rt": return new CGPoint(0.88, 0.10);
                case "menu": return new CGPoint(0.44, 0.10);
                default: return new CGPoint(0.56, 0.10);
            }
        }

        private CGSize EffectiveSize(string key, nfloat cw, nfloat ch)
        {
            float s = _overlayScale * _size[key];
            float k = EditorScale(cw, ch);
            switch (key)
            {
                case "stick": return new CGSize(130 * s * k, 130 * s * k);
                case "abxy":
                    float d = 52 * s;
                    float side = 2 * d + 32 * s;
                    return new CGSize(side * k, side * k);
                case "lt":
                case "rt": return new CGSize(130 * s * k, 50 * s * k);
                default: return new CGSize(90 * s * k, 34 * s * k);
            }
        }

        private float EditorScale(nfloat cw, nfloat ch)
        {
            return (float)Math.Min(cw / VirtualW, ch / VirtualH);
        }

        private CGPoint GhostCenter(string key, nfloat cw, nfloat ch)
        {
            CGSize eff = EffectiveSize(key, cw, ch);
            float halfW = (float)eff.Width / 2f / (float)cw;
            float halfH = (float)eff.Height / 2f / (float)ch;
            CGPoint p = _pos[key];
            double cx = Math.Min(Math.Max(halfW, p.X), 1.0 - halfW);
            double cy = Math.Min(Math.Max(halfH, p.Y), 1.0 - halfH);
            return new CGPoint(cx, cy);
        }

        private void SetPos(string key, CGPoint n)
        {
            nfloat cw = _canvas.Bounds.Width;
            nfloat ch = _canvas.Bounds.Height;
            CGSize eff = EffectiveSize(key, cw, ch);
            float halfW = (float)eff.Width / 2f / (float)cw;
            float halfH = (float)eff.Height / 2f / (float)ch;
            double cx = Math.Min(Math.Max(halfW, n.X), 1.0 - halfW);
            double cy = Math.Min(Math.Max(halfH, n.Y), 1.0 - halfH);
            _pos[key] = new CGPoint(cx, cy);
            LayoutAll();
        }

        private CGRect GhostFrame(string key, nfloat cw, nfloat ch)
        {
            CGPoint c = GhostCenter(key, cw, ch);
            CGSize eff = EffectiveSize(key, cw, ch);
            return new CGRect(c.X * cw - eff.Width / 2, c.Y * ch - eff.Height / 2, eff.Width, eff.Height);
        }

        private bool Overlaps(string key, nfloat cw, nfloat ch)
        {
            CGRect f = GhostFrame(key, cw, ch);
            foreach (string other in ElementKeys)
            {
                if (other == key)
                {
                    continue;
                }
                if (f.IntersectsWith(GhostFrame(other, cw, ch)))
                {
                    return true;
                }
            }
            return false;
        }

        // ---------- actions ----------

        private void Select(string key)
        {
            if (_selected != key)
            {
                _selected = key;
                LauncherUI.Haptic();
                LayoutAll();
            }
        }

        private void Save()
        {
            NSMutableDictionary pos = new NSMutableDictionary();
            NSMutableDictionary sizes = new NSMutableDictionary();
            NSMutableDictionary opacities = new NSMutableDictionary();
            NSMutableDictionary enabled = new NSMutableDictionary();
            foreach (string key in ElementKeys)
            {
                NSString k = new NSString(key);
                CGPoint raw = _pos[key];
                pos[k] = new NSDictionary(
                    new NSString("x"), NSNumber.FromDouble(raw.X),
                    new NSString("y"), NSNumber.FromDouble(raw.Y));
                sizes[k] = NSNumber.FromDouble(_size[key]);
                opacities[k] = NSNumber.FromDouble(_opacity[key]);
                enabled[k] = NSNumber.FromBoolean(_enabled[key]);
            }
            _cfg[new NSString("positions")] = pos;
            _cfg[new NSString("elementSizes")] = sizes;
            _cfg[new NSString("elementOpacity")] = opacities;
            _cfg[new NSString("elementEnabled")] = enabled;

            // Snapshot for the Custom preset chip (re-appliable later).
            NSMutableDictionary custom = new NSMutableDictionary();
            custom[new NSString("positions")] = NSDictionary.FromObjectsAndKeys(
                ToNSObjectArray(pos.Values), ToNSObjectArray(pos.Keys));
            custom[new NSString("elementSizes")] = NSDictionary.FromObjectsAndKeys(
                ToNSObjectArray(sizes.Values), ToNSObjectArray(sizes.Keys));
            custom[new NSString("elementOpacity")] = NSDictionary.FromObjectsAndKeys(
                ToNSObjectArray(opacities.Values), ToNSObjectArray(opacities.Keys));
            custom[new NSString("elementEnabled")] = NSDictionary.FromObjectsAndKeys(
                ToNSObjectArray(enabled.Values), ToNSObjectArray(enabled.Keys));
            custom[new NSString("overlayScale")] = NSNumber.FromDouble(_overlayScale);

            NSMutableDictionary presets = _cfg[new NSString("customPresets")] as NSMutableDictionary;
            if (presets == null)
            {
                presets = new NSMutableDictionary();
            }
            presets[new NSString("Custom")] = custom;
            _cfg[new NSString("customPresets")] = presets;

            LauncherUI.SetStr(_cfg, "layoutPreset", "Custom");
            LauncherUI.SaveConfig(_cfg);
            LauncherUI.Haptic();
            Dismiss();
        }

        private static NSObject[] ToNSObjectArray(System.Collections.ICollection source)
        {
            NSObject[] array = new NSObject[source.Count];
            int i = 0;
            foreach (NSObject item in source)
            {
                array[i] = item;
                i++;
            }
            return array;
        }

        private void ConfirmReset()
        {
            UIAlertController alert = UIAlertController.Create(
                "Reset to default layout?",
                "All elements return to Default positions, sizes and opacity. Save to keep it.",
                UIAlertControllerStyle.Alert);
            alert.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, null));
            alert.AddAction(UIAlertAction.Create("Reset", UIAlertActionStyle.Destructive, delegate
            {
                foreach (string key in ElementKeys)
                {
                    _pos[key] = DefaultPos(key);
                    _size[key] = 1.0f;
                    _opacity[key] = LauncherUI.GetFloat(_cfg, "overlayOpacity", 0.35f);
                    _enabled[key] = true;
                }
                LayoutAll();
            }));
            PresentViewController(alert, true, null);
        }

        private void Dismiss()
        {
            Action d = _onDone;
            _onDone = null;
            if (d != null)
            {
                d();
            }
        }

        private UIButton MakeButton(string title, Action action)
        {
            UIButton b = UIButton.FromType(UIButtonType.System);
            b.SetTitle(title, UIControlState.Normal);
            b.SetTitleColor(UIColor.White, UIControlState.Normal);
            b.Font = UIFont.SystemFontOfSize(13);
            b.BackgroundColor = UIColor.FromRGBA(1f, 1f, 1f, 0.12f);
            b.Layer.CornerRadius = 8;
            b.TouchUpInside += delegate
            {
                LauncherUI.Haptic();
                action();
            };
            return b;
        }
    }
}
