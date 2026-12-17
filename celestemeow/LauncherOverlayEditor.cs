using System;
using System.Collections.Generic;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using UIKit;

namespace celestemeow
{
    /// <summary>
    /// Full-screen overlay layout editor (C# port of the redesigned
    /// OverlayEditorView.swift — TRUE FULL-SCREEN WYSIWYG):
    /// - The canvas fills the ENTIRE screen (no header rows, no permanent
    ///   slider panel). Elements render at their REAL size/opacity using the
    ///   same formulas as the native overlay; positions stay normalized to
    ///   the SAFE-AREA rect (editor == OverlayGeometry == native overlay).
    /// - Background = "EditorPreviewBG" asset (Celeste title screen), aspect
    ///   fill, dimmed ~60%; falls back to plain dark when absent. A dashed
    ///   centered 16:9 rect shows where the game really renders, with dim
    ///   letterbox bars outside it.
    /// - Toolbar is HIDDEN by default: tap empty canvas to reveal (or
    ///   deselect); it auto-hides after ~3s of no interaction and never
    ///   hides while dragging/pinching/sliding or while an alert is shown.
    ///   Per-element Size/Opacity/Visible live in a compact popover placed
    ///   on the OPPOSITE side of the selected element.
    /// - Red hatched safe zones (notch/island + home strip, min margins
    ///   12pt sides / 20pt bottom) show while an element is selected; drops
    ///   are clamped live to the nearest valid spot and the element tints
    ///   red when its frame presses against an edge.
    /// - Draft semantics: edits touch local copies only; Save commits into
    ///   the shared "CelesteLauncherConfig" blob (layoutPreset="Custom" +
    ///   snapshot), Cancel discards without touching anything.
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
        private readonly float _buttonGap;

        private string _selected = null;
        private bool _snap = true;
        private bool _showGrid = true;
        private bool _toolbarVisible = false;
        private bool _interacting = false;
        private int _hideToken = 0;
        private NSTimer _hideTimer;

        private CGPoint _panStartNorm;
        private nfloat _pinchStartSize = 1.0f;

        // Chrome
        private UIView _canvas;
        private UIView _bgImage;         // may stay null when asset absent
        private UIView _letterbox;
        private UIView _frameBorder;
        private UILabel _hintLabel;
        private UIView _toolbar;
        private UIScrollView _toolbarScroll;
        private UIView _popover;
        private UISlider _sizeSlider;
        private UISlider _opacitySlider;
        private UISwitch _visibleSwitch;
        private readonly List<UIButton> _chips = new List<UIButton>();
        private UIButton _snapButton;
        private UIButton _gridButton;
        private readonly Dictionary<string, UIView> _zoneBands = new Dictionary<string, UIView>();
        private CAShapeLayer _grid;
        private readonly Dictionary<string, UIView> _ghosts = new Dictionary<string, UIView>();

        public OverlayEditorController(NSMutableDictionary cfg, Action onDone)
        {
            _cfg = cfg;
            _onDone = onDone;
            _overlayScale = LauncherUI.GetFloat(cfg, "overlayScale", 1.0f);
            _buttonGap = LauncherUI.GetFloat(cfg, "buttonGap", 32f);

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

            BuildBackground();
            BuildCanvas();
            BuildZones();
            BuildToolbar();
            BuildPopover();
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            LayoutChrome();
            LayoutAll();
        }

        // ---------- geometry helpers ----------

        private CGRect SafeRect()
        {
            UIEdgeInsets i = View.SafeAreaInsets;
            CGRect b = View.Bounds;
            return new CGRect(i.Left, i.Top,
                Math.Max(0, b.Width - i.Left - i.Right),
                Math.Max(0, b.Height - i.Top - i.Bottom));
        }

        /// Drop-valid rect: safe area minus the minimum margins (12pt top and
        /// sides, 20pt bottom) — everything outside is drawn RED while editing.
        private CGRect ValidRect()
        {
            CGRect s = SafeRect();
            return new CGRect(s.X + 12, s.Y + 12,
                Math.Max(0, s.Width - 24),
                Math.Max(0, s.Height - 32));
        }

        /// Largest centered 16:9 rect = where the game really renders.
        private CGRect GameFrame()
        {
            CGRect b = View.Bounds;
            nfloat w = b.Width;
            nfloat h = w * 9f / 16f;
            if (h > b.Height)
            {
                h = b.Height;
                w = h * 16f / 9f;
            }
            return new CGRect((b.Width - w) / 2, (b.Height - h) / 2, w, h);
        }

        private float ElementScale(string key)
        {
            return _overlayScale * _size[key];
        }

        // ---------- construction ----------

        private void BuildBackground()
        {
            UIImage img = UIImage.FromBundle("EditorPreviewBG");
            if (img != null)
            {
                _bgImage = new UIImageView(img);
                _bgImage.ContentMode = UIViewContentMode.ScaleAspectFill;
                _bgImage.ClipsToBounds = true;
                _bgImage.UserInteractionEnabled = false;
                View.AddSubview(_bgImage);
            }

            UIView dim = new UIView();
            dim.BackgroundColor = UIColor.FromRGBA(0f, 0f, 0f, 0.60f);
            dim.UserInteractionEnabled = false;
            View.AddSubview(dim);
            _letterbox = dim;   // frame recomputed in LayoutChrome (hole + bars)

            // Dashed outline of the centered 16:9 game frame.
            UIView border = new UIView();
            border.UserInteractionEnabled = false;
            CAShapeLayer line = new CAShapeLayer();
            line.StrokeColor = UIColor.FromRGBA(1f, 1f, 1f, 0.30f).CGColor;
            line.FillColor = UIColor.Clear.CGColor;
            line.LineWidth = 1f;
            line.LineDashPattern = new NSNumber[] { new NSNumber(6), new NSNumber(5) };
            border.Layer.AddSublayer(line);
            border.Tag = 911;
            View.AddSubview(border);
            _frameBorder = border;

            // Faint hint: the toolbar is hidden by default, tell the user how
            // to reveal it (tap any empty spot of the canvas).
            _hintLabel = new UILabel();
            _hintLabel.Text = "Tap anywhere to open the toolbox";
            _hintLabel.Font = UIFont.SystemFontOfSize(13);
            _hintLabel.TextAlignment = UITextAlignment.Center;
            _hintLabel.TextColor = UIColor.FromRGBA(1f, 1f, 1f, 0.45f);
            _hintLabel.UserInteractionEnabled = false;
            View.AddSubview(_hintLabel);
        }

        private void BuildCanvas()
        {
            _canvas = new UIView();
            _canvas.BackgroundColor = UIColor.Clear;
            View.AddSubview(_canvas);

            _grid = new CAShapeLayer();
            _grid.StrokeColor = UIColor.FromRGBA(1f, 1f, 1f, 0.09f).CGColor;
            _grid.LineWidth = 0.5f;
            _grid.Hidden = true;
            _canvas.Layer.AddSublayer(_grid);

            // Empty-canvas tap: deselect, or toggle the toolbar. The gesture
            // lives on the canvas; touches that land on a ghost (g.View is a
            // subview) are ignored here so selection is never undone.
            UITapGestureRecognizer canvasTap = new UITapGestureRecognizer((UITapGestureRecognizer g) =>
            {
                if (g.View != _canvas)
                {
                    return;
                }
                CanvasTapped();
            });
            _canvas.AddGestureRecognizer(canvasTap);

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
            ghost.Layer.BorderWidth = 1.5f;
            ghost.Layer.BorderColor = UIColor.FromRGBA(1f, 1f, 1f, 0.25f).CGColor;
            ghost.UserInteractionEnabled = true;

            UILabel label = new UILabel();
            label.Tag = 100;
            label.TextAlignment = UITextAlignment.Center;
            label.Font = UIFont.BoldSystemFontOfSize(13);
            label.TextColor = UIColor.White;
            label.AdjustsFontSizeToFitWidth = true;
            label.MinimumFontSize = 9f;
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
                    _interacting = true;
                    Select(key);
                    CGPoint n = _pos[key];
                    _panStartNorm = new CGPoint(n.X, n.Y);
                    return;
                }
                if (g.State == UIGestureRecognizerState.Changed || g.State == UIGestureRecognizerState.Ended)
                {
                    CGSize safe = SafeRect().Size;
                    if (safe.Width < 1 || safe.Height < 1)
                    {
                        return;
                    }
                    double nx = _panStartNorm.X + t.X / safe.Width;
                    double ny = _panStartNorm.Y + t.Y / safe.Height;
                    if (_snap)
                    {
                        nx = Math.Round(nx * 20.0) / 20.0;
                        ny = Math.Round(ny * 20.0) / 20.0;
                    }
                    SetPos(key, new CGPoint(nx, ny));
                    if (g.State == UIGestureRecognizerState.Ended)
                    {
                        _interacting = false;
                        LauncherUI.Haptic();
                        KeepToolbar();
                    }
                }
            });
            ghost.AddGestureRecognizer(pan);

            UITapGestureRecognizer tap = new UITapGestureRecognizer((UITapGestureRecognizer g) => Select(key));
            ghost.AddGestureRecognizer(tap);

            UIPinchGestureRecognizer pinch = new UIPinchGestureRecognizer(delegate (UIPinchGestureRecognizer g)
            {
                if (g.State == UIGestureRecognizerState.Began)
                {
                    _interacting = true;
                    _pinchStartSize = _size[key];
                    Select(key);
                }
                if (g.State == UIGestureRecognizerState.Changed || g.State == UIGestureRecognizerState.Ended)
                {
                    float s = (float)(_pinchStartSize * g.Scale);
                    _size[key] = Math.Min(2.0f, Math.Max(0.4f, s));
                    if (g.State == UIGestureRecognizerState.Ended)
                    {
                        _interacting = false;
                        LauncherUI.Haptic();
                        KeepToolbar();
                    }
                    LayoutAll();
                }
            });
            ghost.AddGestureRecognizer(pinch);

            return ghost;
        }

        private void BuildZones()
        {
            string[] zones = { "top", "bottom", "left", "right" };
            foreach (string z in zones)
            {
                UIView band = new UIView();
                band.BackgroundColor = UIColor.FromRGBA(1f, 0.20f, 0.20f, 0.14f);
                band.UserInteractionEnabled = false;
                band.Hidden = true;

                UILabel l = new UILabel();
                l.Text = "UNSAFE";
                l.Font = UIFont.BoldSystemFontOfSize(9);
                l.TextColor = UIColor.FromRGBA(1f, 0.20f, 0.20f, 0.75f);
                l.TextAlignment = UITextAlignment.Center;
                l.Tag = 201;
                l.UserInteractionEnabled = false;
                band.AddSubview(l);

                View.AddSubview(band);
                _zoneBands[z] = band;
            }
        }

        private void BuildToolbar()
        {
            _toolbar = new UIView();
            _toolbar.BackgroundColor = UIColor.FromRGBA(0f, 0f, 0f, 0.82f);
            _toolbar.Hidden = true;
            View.AddSubview(_toolbar);

            UIView hairline = new UIView();
            hairline.BackgroundColor = UIColor.FromRGBA(1f, 1f, 1f, 0.14f);
            hairline.UserInteractionEnabled = false;
            hairline.Tag = 202;
            _toolbar.AddSubview(hairline);

            _toolbarScroll = new UIScrollView();
            _toolbarScroll.ShowsHorizontalScrollIndicator = false;
            _toolbar.AddSubview(_toolbarScroll);

            nfloat x = 12;
            _snapButton = MakeButton("Snap", delegate
            {
                _snap = !_snap;
                StyleSnapGrid();
                LayoutAll();
                KeepToolbar();
            });
            _snapButton.Frame = new CGRect(x, 6, 64, 44);
            x += 64 + 8;
            _toolbarScroll.AddSubview(_snapButton);

            _gridButton = MakeButton("Grid", delegate
            {
                _showGrid = !_showGrid;
                StyleSnapGrid();
                LayoutAll();
                KeepToolbar();
            });
            _gridButton.Frame = new CGRect(x, 6, 60, 44);
            x += 60 + 8;
            _toolbarScroll.AddSubview(_gridButton);

            UIButton reset = MakeButton("Reset", delegate
            {
                KeepToolbar();
                ConfirmReset();
            });
            reset.Frame = new CGRect(x, 6, 68, 44);
            x += 68 + 8;
            _toolbarScroll.AddSubview(reset);

            UIButton cancel = MakeButton("Cancel", delegate
            {
                KeepToolbar();
                CancelEdit();
            });
            cancel.Frame = new CGRect(x, 6, 72, 44);
            x += 72 + 8;
            _toolbarScroll.AddSubview(cancel);

            UIButton save = MakeButton("Save", delegate { Save(); });
            save.Frame = new CGRect(x, 6, 62, 44);
            x += 62 + 14;
            _toolbarScroll.AddSubview(save);

            UIView sep = new UIView();
            sep.BackgroundColor = UIColor.FromRGBA(1f, 1f, 1f, 0.25f);
            sep.Frame = new CGRect(x, 15, 1, 26);
            x += 1 + 14;
            sep.UserInteractionEnabled = false;
            _toolbarScroll.AddSubview(sep);

            for (int i = 0; i < ElementKeys.Length; i++)
            {
                string key = ElementKeys[i];
                UIButton chip = MakeButton(ElementLabels[i], delegate
                {
                    Select(key);
                    KeepToolbar();
                });
                chip.Frame = new CGRect(x, 8, Math.Max(64, ElementLabels[i].Length * 9 + 24), 40);
                _chipsScrollWidth = x + chip.Frame.Width + 12;
                _toolbarScroll.AddSubview(chip);
                _chips.Add(chip);
                x += chip.Frame.Width + 8;
            }
            _toolbarScroll.ContentSize = new CGSize(_chipsScrollWidth, 56);
        }

        private nfloat _chipsScrollWidth;

        private void BuildPopover()
        {
            _popover = new UIView();
            _popover.Layer.CornerRadius = 14;
            _popover.Layer.BorderWidth = 1;
            _popover.Layer.BorderColor = UIColor.FromRGBA(1f, 1f, 1f, 0.18f).CGColor;
            _popover.BackgroundColor = UIColor.FromRGBA(0f, 0f, 0f, 0.82f);
            _popover.Hidden = true;
            View.AddSubview(_popover);

            UILabel title = new UILabel();
            title.Tag = 210;
            title.Font = UIFont.SystemFontOfSize(11);
            title.TextColor = UIColor.FromRGBA(1f, 1f, 1f, 0.65f);
            title.UserInteractionEnabled = false;
            _popover.AddSubview(title);

            UILabel sizeLabel = new UILabel();
            sizeLabel.Text = "Size";
            sizeLabel.Font = UIFont.SystemFontOfSize(10);
            sizeLabel.TextColor = UIColor.FromRGBA(1f, 1f, 1f, 0.6f);
            sizeLabel.UserInteractionEnabled = false;
            sizeLabel.Tag = 211;
            _popover.AddSubview(sizeLabel);

            _sizeSlider = new UISlider();
            _sizeSlider.MinValue = 0.4f;
            _sizeSlider.MaxValue = 2.0f;
            _sizeSlider.TouchDown += delegate { _interacting = true; };
            _sizeSlider.TouchUpInside += delegate { SliderEditingEnded(); };
            _sizeSlider.TouchUpOutside += delegate { SliderEditingEnded(); };
            _sizeSlider.ValueChanged += delegate
            {
                if (_selected != null)
                {
                    _size[_selected] = _sizeSlider.Value;
                }
                LayoutAll();
            };
            _popover.AddSubview(_sizeSlider);

            UILabel opLabel = new UILabel();
            opLabel.Text = "Opacity";
            opLabel.Font = UIFont.SystemFontOfSize(10);
            opLabel.TextColor = UIColor.FromRGBA(1f, 1f, 1f, 0.6f);
            opLabel.UserInteractionEnabled = false;
            opLabel.Tag = 212;
            _popover.AddSubview(opLabel);

            _opacitySlider = new UISlider();
            _opacitySlider.MinValue = 0.1f;
            _opacitySlider.MaxValue = 1.0f;
            _opacitySlider.TouchDown += delegate { _interacting = true; };
            _opacitySlider.TouchUpInside += delegate { SliderEditingEnded(); };
            _opacitySlider.TouchUpOutside += delegate { SliderEditingEnded(); };
            _opacitySlider.ValueChanged += delegate
            {
                if (_selected != null)
                {
                    _opacity[_selected] = _opacitySlider.Value;
                }
                LayoutAll();
            };
            _popover.AddSubview(_opacitySlider);

            UILabel visLabel = new UILabel();
            visLabel.Text = "Visible";
            visLabel.Font = UIFont.SystemFontOfSize(10);
            visLabel.TextColor = UIColor.FromRGBA(1f, 1f, 1f, 0.6f);
            visLabel.UserInteractionEnabled = false;
            visLabel.Tag = 213;
            _popover.AddSubview(visLabel);

            _visibleSwitch = new UISwitch();
            _visibleSwitch.ValueChanged += delegate
            {
                if (_selected != null)
                {
                    _enabled[_selected] = _visibleSwitch.On;
                    LauncherUI.Haptic();
                }
                LayoutAll();
                KeepToolbar();
            };
            _popover.AddSubview(_visibleSwitch);
        }

        private void SliderEditingEnded()
        {
            _interacting = false;
            LauncherUI.Haptic();
            KeepToolbar();
        }

        private void StyleSnapGrid()
        {
            _snapButton.BackgroundColor = _snap ? UIColor.White : UIColor.FromRGBA(1f, 1f, 1f, 0.12f);
            _snapButton.SetTitleColor(_snap ? UIColor.Black : UIColor.White, UIControlState.Normal);
            _gridButton.BackgroundColor = _showGrid ? UIColor.White : UIColor.FromRGBA(1f, 1f, 1f, 0.12f);
            _gridButton.SetTitleColor(_showGrid ? UIColor.Black : UIColor.White, UIControlState.Normal);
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

        // ---------- chrome layout ----------

        private void LayoutChrome()
        {
            CGRect b = View.Bounds;
            nfloat w = b.Width;
            nfloat h = b.Height;
            UIEdgeInsets ins = View.SafeAreaInsets;

            if (_bgImage != null)
            {
                _bgImage.Frame = b;
            }
            _letterbox.Frame = b;
            UpdateLetterbox();

            // CRITICAL: the canvas must cover the full screen. A zero-frame
            // parent silently blocks hit-testing for ALL its subviews (the
            // ghosts stay visible but every touch dies here — the frozen
            // editor bug).
            _canvas.Frame = b;
            _canvas.UserInteractionEnabled = true;

            if (_hintLabel != null)
            {
                _hintLabel.Frame = new CGRect(32, h * 0.42f, w - 64, 20);
                _hintLabel.Hidden = _toolbarVisible || _selected != null;
            }

            _toolbar.Frame = new CGRect(0, ins.Top, w, 56);
            _toolbarScroll.Frame = new CGRect(0, 0, w, 56);
            UIView hairline = _toolbar.ViewWithTag(202);
            if (hairline != null)
            {
                hairline.Frame = new CGRect(0, 55, w, 1);
            }
            _toolbar.Alpha = _toolbarVisible ? 1f : 0f;
            _toolbar.Hidden = !_toolbarVisible;

            foreach (KeyValuePair<string, UIView> kv in _zoneBands)
            {
                kv.Value.Frame = ZoneFrame(kv.Key);
                UILabel l = (UILabel)kv.Value.ViewWithTag(201);
                if (l != null)
                {
                    l.Frame = kv.Value.Bounds;
                    l.Hidden = kv.Value.Bounds.Height < 18 || kv.Value.Bounds.Width < 90;
                }
            }
        }

        /// Dim bars OUTSIDE the centered 16:9 game frame (even-odd fill).
        private void UpdateLetterbox()
        {
            if (_letterbox == null)
            {
                return;
            }
            CGRect b = View.Bounds;
            CGRect f = GameFrame();

            if (_letterbox.Layer.Sublayers == null || _letterbox.Layer.Sublayers.Length == 0)
            {
                CAShapeLayer shape = new CAShapeLayer();
                shape.FillColor = UIColor.FromRGBA(0f, 0f, 0f, 0.35f).CGColor;
                shape.FillRule = new NSString("even-odd");
                _letterbox.Layer.AddSublayer(shape);
            }
            CAShapeLayer existing = _letterbox.Layer.Sublayers[0] as CAShapeLayer;
            if (existing != null)
            {
                CGPath p = new CGPath();
                p.AddRect(new CGRect(0, 0, b.Width, b.Height));
                p.AddRect(f);
                existing.Path = p;
                p.Dispose();
                existing.Frame = new CGRect(0, 0, b.Width, b.Height);
            }

            UIView border = View.ViewWithTag(911);
            if (border != null)
            {
                border.Frame = f;
                CAShapeLayer line = border.Layer.Sublayers != null && border.Layer.Sublayers.Length > 0
                    ? border.Layer.Sublayers[0] as CAShapeLayer
                    : null;
                if (line != null)
                {
                    CGPath lp = CGPath.FromRect(border.Bounds);
                    line.Path = lp;
                    lp.Dispose();
                    line.Frame = border.Bounds;
                }
            }
        }

        private CGRect ZoneFrame(string zone)
        {
            CGRect s = View.Bounds;
            CGRect v = ValidRect();
            switch (zone)
            {
                case "top": return new CGRect(0, 0, s.Width, v.Y);
                case "bottom": return new CGRect(0, v.GetMaxY(), s.Width, Math.Max(0, s.Height - v.GetMaxY()));
                case "left": return new CGRect(0, v.Y, v.X, v.Height);
                default: return new CGRect(v.GetMaxX(), v.Y, Math.Max(0, s.Width - v.GetMaxX()), v.Height);
            }
        }

        // ---------- element layout / rendering ----------

        private void LayoutAll()
        {
            if (_canvas == null)
            {
                return;
            }
            CGRect safe = SafeRect();
            CGRect valid = ValidRect();
            nfloat cw = safe.Width;
            nfloat ch = safe.Height;
            if (cw < 1 || ch < 1)
            {
                return;
            }

            UpdateGrid();

            foreach (string key in ElementKeys)
            {
                CGSize eff = EffectiveSize(key, cw, ch);
                UIView ghost = _ghosts[key];
                nfloat gw = (nfloat)eff.Width;
                nfloat gh = (nfloat)eff.Height;

                CGPoint center = GhostCenter(key, safe);
                ghost.Frame = new CGRect(0, 0, gw, gh);
                ghost.Center = new CGPoint(safe.X + (nfloat)center.X * cw, safe.Y + (nfloat)center.Y * ch);

                bool isSel = _selected == key;
                bool isOn = _enabled[key];
                bool overlap = isSel && Overlaps(key, cw, ch);
                bool edge = isSel && TouchesValidEdge(key, valid);

                ghost.Alpha = (nfloat)(_opacity[key] * (isOn ? 1.0 : 0.18));
                ghost.Layer.BorderColor = edge
                    ? UIColor.FromRGBA(1f, 0.20f, 0.20f, 0.9f).CGColor
                    : overlap
                        ? UIColor.Red.CGColor
                        : isSel
                            ? AccentFor(key).CGColor
                            : UIColor.FromRGBA(1f, 1f, 1f, 0.25f).CGColor;
                ghost.Layer.BorderWidth = edge ? 3f : (isSel ? 2f : 1.5f);
                ghost.Layer.CornerRadius = key == "stick" ? gw / 2 : 10;
                ghost.Layer.ShadowColor = (isSel && !overlap) ? AccentFor(key).CGColor : UIColor.Clear.CGColor;
                ghost.Layer.ShadowOpacity = (isSel && !overlap) ? 0.8f : 0f;
                ghost.Layer.ShadowRadius = 10;
                ghost.BackgroundColor = key == "stick"
                    ? UIColor.FromRGBA(1f, 1f, 1f, 0.12f)
                    : UIColor.FromRGBA(1f, 1f, 1f, 0.10f);

                UILabel label = (UILabel)ghost.ViewWithTag(100);
                if (label != null)
                {
                    label.Frame = new CGRect(0, 0, gw, gh);
                    string txt = (key == "stick" || key == "abxy") ? "" : key.ToUpper();
                    label.Text = txt;
                }
                if (key == "abxy")
                {
                    LayoutAbxy(ghost, s: ElementScale(key));
                }
            }

            for (int i = 0; i < _chips.Count; i++)
            {
                string key = ElementKeys[i];
                UIButton chip = _chips[i];
                chip.BackgroundColor = _selected == key ? UIColor.White : UIColor.FromRGBA(1f, 1f, 1f, 0.12f);
                chip.SetTitleColor(_selected == key ? UIColor.Black : UIColor.White, UIControlState.Normal);
            }
            StyleSnapGrid();

            bool zonesOn = _selected != null;
            foreach (KeyValuePair<string, UIView> kv in _zoneBands)
            {
                kv.Value.Hidden = !zonesOn;
            }

            // Popover: visible only while an element is selected AND the
            // toolbar is up; placed on the OPPOSITE side of the element.
            bool popOn = _selected != null && _toolbarVisible;
            _popover.Hidden = !popOn;
            if (popOn)
            {
                CGPoint c = GhostCenter(_selected, safe);
                bool elementNearTop = (safe.Y + (nfloat)c.Y * ch) < View.Bounds.Height / 2;
                nfloat pw = View.Bounds.Width - 32;
                if (pw > 460)
                {
                    pw = 460;
                }
                nfloat ph = 96;
                nfloat px = (View.Bounds.Width - pw) / 2;
                nfloat py = elementNearTop
                    ? View.Bounds.Height - View.SafeAreaInsets.Bottom - ph - 8
                    : View.SafeAreaInsets.Top + 64;
                _popover.Frame = new CGRect(px, py, pw, ph);

                UILabel title = (UILabel)_popover.ViewWithTag(210);
                if (title != null)
                {
                    title.Frame = new CGRect(12, 4, pw - 24, 14);
                    title.Text = ElementLabel(_selected) + "  ·  drag on canvas · pinch = resize";
                }
                UILabel sizeLabel = (UILabel)_popover.ViewWithTag(211);
                UILabel opLabel = (UILabel)_popover.ViewWithTag(212);
                UILabel visLabel = (UILabel)_popover.ViewWithTag(213);
                if (sizeLabel != null)
                {
                    sizeLabel.Frame = new CGRect(12, 24, 40, 16);
                }
                if (opLabel != null)
                {
                    opLabel.Frame = new CGRect(12, 54, 52, 16);
                }
                _sizeSlider.Frame = new CGRect(68, 22, pw - 92, 30);
                _opacitySlider.Frame = new CGRect(68, 52, pw - 180, 30);
                if (visLabel != null)
                {
                    visLabel.Frame = new CGRect(pw - 104, 54, 50, 16);
                }
                _visibleSwitch.Frame = new CGRect(pw - 50, 50, 51, 31);

                _sizeSlider.Value = _size[_selected];
                _opacitySlider.Value = _opacity[_selected];
                _visibleSwitch.On = _enabled[_selected];
            }
        }

        private string ElementLabel(string key)
        {
            for (int i = 0; i < ElementKeys.Length; i++)
            {
                if (ElementKeys[i] == key)
                {
                    return ElementLabels[i];
                }
            }
            return key;
        }

        private void UpdateGrid()
        {
            _grid.Hidden = !(_snap && _showGrid && _toolbarVisible);
            if (_grid.Hidden)
            {
                return;
            }
            CGRect s = SafeRect();
            CGPath path = new CGPath();
            for (int i = 0; i <= 20; i++)
            {
                nfloat x = s.Width * i / 20f;
                path.MoveToPoint(new CGPoint(s.X + x, s.Y));
                path.AddLineToPoint(new CGPoint(s.X + x, s.Y + s.Height));
                nfloat y = s.Height * i / 20f;
                path.MoveToPoint(new CGPoint(s.X, s.Y + y));
                path.AddLineToPoint(new CGPoint(s.X + s.Width, s.Y + y));
            }
            _grid.Path = path;
            path.Dispose();
            _grid.Frame = new CGRect(0, 0, View.Bounds.Width, View.Bounds.Height);
        }

        private void LayoutAbxy(UIView ghost, float s)
        {
            float d = 52f * s;
            float gap = _buttonGap * s;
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
            float s = ElementScale(key);
            float k = EditorScale(cw, ch);
            switch (key)
            {
                case "stick": return new CGSize(130 * s * k, 130 * s * k);
                case "abxy":
                    float d = 52 * s;
                    float side = 2 * d + _buttonGap * s;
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

        private CGPoint GhostCenter(string key, CGRect safe)
        {
            CGSize eff = EffectiveSize(key, safe.Width, safe.Height);
            float halfW = (float)eff.Width / 2f / (float)safe.Width;
            float halfH = (float)eff.Height / 2f / (float)safe.Height;
            CGPoint p = _pos[key];
            double cx = Math.Min(Math.Max(halfW, p.X), 1.0 - halfW);
            double cy = Math.Min(Math.Max(halfH, p.Y), 1.0 - halfH);
            return new CGPoint(cx, cy);
        }

        private void SetPos(string key, CGPoint n)
        {
            CGRect safe = SafeRect();
            CGRect valid = ValidRect();
            CGSize eff = EffectiveSize(key, safe.Width, safe.Height);
            double cx = safe.X + n.X * safe.Width;
            double cy = safe.Y + n.Y * safe.Height;
            cx = Math.Min(Math.Max(valid.X + eff.Width / 2, cx), valid.GetMaxX() - eff.Width / 2);
            cy = Math.Min(Math.Max(valid.Y + eff.Height / 2, cy), valid.GetMaxY() - eff.Height / 2);
            _pos[key] = new CGPoint(
                (cx - safe.X) / Math.Max(safe.Width, 1),
                (cy - safe.Y) / Math.Max(safe.Height, 1));
            LayoutAll();
        }

        private CGRect GhostFrame(string key, CGRect safe)
        {
            CGPoint c = GhostCenter(key, safe);
            CGSize eff = EffectiveSize(key, safe.Width, safe.Height);
            return new CGRect(
                safe.X + (nfloat)(c.X * safe.Width) - (nfloat)(eff.Width / 2),
                safe.Y + (nfloat)(c.Y * safe.Height) - (nfloat)(eff.Height / 2),
                (nfloat)eff.Width, (nfloat)eff.Height);
        }

        private bool Overlaps(string key, nfloat cw, nfloat ch)
        {
            CGRect safe = SafeRect();
            CGRect f = GhostFrame(key, safe);
            foreach (string other in ElementKeys)
            {
                if (other == key)
                {
                    continue;
                }
                if (f.IntersectsWith(GhostFrame(other, safe)))
                {
                    return true;
                }
            }
            return false;
        }

        private bool TouchesValidEdge(string key, CGRect valid)
        {
            CGRect safe = SafeRect();
            CGRect f = GhostFrame(key, safe);
            return f.X <= valid.X + 1 || f.GetMaxX() >= valid.GetMaxX() - 1 ||
                   f.Y <= valid.Y + 1 || f.GetMaxY() >= valid.GetMaxY() - 1;
        }

        private UIColor AccentFor(string key)
        {
            switch (key)
            {
                case "abxy": return UIColor.FromRGB(1f, 0.52f, 0.63f);
                case "lt":
                case "rt": return UIColor.FromRGB(0.99f, 0.88f, 0.28f);
                case "menu":
                case "enter": return UIColor.FromRGB(0.37f, 0.92f, 0.83f);
                default: return UIColor.White;
            }
        }

        // ---------- toolbar show / auto-hide ----------

        private void CanvasTapped()
        {
            if (_selected != null)
            {
                _selected = null;
                LayoutAll();
                KeepToolbar();
            }
            else if (_toolbarVisible)
            {
                HideToolbar();
            }
            else
            {
                ShowToolbar();
            }
        }

        private void ShowToolbar()
        {
            if (_toolbarVisible)
            {
                KeepToolbar();
                return;
            }
            _toolbarVisible = true;
            LayoutChrome();
            LayoutAll();
            _toolbar.Hidden = false;
            _toolbar.Alpha = 0f;
            UIView.Animate(0.25, delegate { _toolbar.Alpha = 1f; });
            KeepToolbar();
        }

        private void HideToolbar()
        {
            if (!_toolbarVisible)
            {
                return;
            }
            _toolbarVisible = false;
            _popover.Hidden = true;
            UIView.Animate(0.25, delegate { _toolbar.Alpha = 0f; }, delegate
            {
                if (!_toolbarVisible)
                {
                    _toolbar.Hidden = true;
                }
            });
            LayoutAll();
        }

        /// Re-arm the ~3s auto-hide timer. Every interaction invalidates the
        /// previous timer; hide is skipped while a gesture, slider edit or
        /// alert is active.
        private void KeepToolbar()
        {
            if (!_toolbarVisible)
            {
                return;
            }
            _hideToken++;
            int token = _hideToken;
            if (_hideTimer != null)
            {
                _hideTimer.Invalidate();
                _hideTimer.Dispose();
                _hideTimer = null;
            }
            _hideTimer = NSTimer.CreateScheduledTimer(3.0, (NSTimer t) =>
            {
                if (token == _hideToken && _toolbarVisible && !_interacting && PresentedViewController == null)
                {
                    HideToolbar();
                }
            });
        }

        // ---------- actions (draft semantics: nothing persists until Save) ----------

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

        private bool IsDirty()
        {
            NSDictionary savedPos = _cfg[new NSString("positions")] as NSDictionary;
            NSDictionary savedSize = _cfg[new NSString("elementSizes")] as NSDictionary;
            NSDictionary savedOpacity = _cfg[new NSString("elementOpacity")] as NSDictionary;
            NSDictionary savedEnabled = _cfg[new NSString("elementEnabled")] as NSDictionary;

            foreach (string key in ElementKeys)
            {
                NSString k = new NSString(key);
                CGPoint p = _pos[key];
                NSDictionary pd = savedPos != null ? savedPos[k] as NSDictionary : null;
                if (pd != null)
                {
                    NSNumber x = pd[new NSString("x")] as NSNumber;
                    NSNumber y = pd[new NSString("y")] as NSNumber;
                    if (x != null && y != null &&
                        (Math.Abs(x.DoubleValue - p.X) > 1e-6 || Math.Abs(y.DoubleValue - p.Y) > 1e-6))
                    {
                        return true;
                    }
                }
                else if (p.X != DefaultPos(key).X || p.Y != DefaultPos(key).Y)
                {
                    return true;
                }

                NSNumber savedN = savedSize != null ? savedSize[k] as NSNumber : null;
                if (savedN != null && Math.Abs((float)savedN.DoubleValue - _size[key]) > 1e-6)
                {
                    return true;
                }
                NSNumber savedO = savedOpacity != null ? savedOpacity[k] as NSNumber : null;
                float baseO = savedO != null ? (float)savedO.DoubleValue
                    : LauncherUI.GetFloat(_cfg, "overlayOpacity", 0.35f);
                if (Math.Abs(baseO - _opacity[key]) > 1e-6)
                {
                    return true;
                }
                NSNumber savedE = savedEnabled != null ? savedEnabled[k] as NSNumber : null;
                bool baseE = savedE == null || savedE.BoolValue;
                if (baseE != _enabled[key])
                {
                    return true;
                }
            }
            return false;
        }

        private void CancelEdit()
        {
            if (IsDirty())
            {
                UIAlertController alert = UIAlertController.Create(
                    "Discard unsaved changes?",
                    "Your layout edits in this session will be lost.",
                    UIAlertControllerStyle.Alert);
                alert.AddAction(UIAlertAction.Create("Keep editing", UIAlertActionStyle.Cancel, delegate { KeepToolbar(); }));
                alert.AddAction(UIAlertAction.Create("Discard", UIAlertActionStyle.Destructive, delegate { Dismiss(); }));
                PresentViewController(alert, true, null);
            }
            else
            {
                Dismiss();
            }
        }

        private void ConfirmReset()
        {
            UIAlertController alert = UIAlertController.Create(
                "Reset to default layout?",
                "All elements return to Default positions, sizes and opacity. Save to keep it.",
                UIAlertControllerStyle.Alert);
            alert.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, delegate { KeepToolbar(); }));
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
                KeepToolbar();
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
    }
}
