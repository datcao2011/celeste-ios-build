using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Foundation;

namespace celestemeow
{
    /// <summary>
    /// Reads the launcher's "CelesteLauncherConfig" JSON blob (written by the
    /// SwiftUI launcher into NSUserDefaults) and applies game-side settings to
    /// the running Celeste (FNA) instance via reflection.
    ///
    /// Celeste ships as a compiled assembly (Celeste.dll), so everything here
    /// is reflection-based and individually guarded — a missing member only
    /// logs and skips, it never crashes the game.
    ///
    /// Applied settings:
    ///   fpsCap         -> Game.TargetElapsedTime / IsFixedTimeStep (-1 = uncapped)
    ///   vsync          -> Celeste.Settings.Instance.VSync (+ GraphicsDeviceManager
    ///                     SynchronizeWithVerticalRetrace when reachable)
    ///   resolutionScale-> GraphicsDeviceManager.PreferredBackBuffer* when reachable
    ///   master/music/sfx volumes -> Celeste.Settings.Instance.*Volume
    ///
    /// Native-side settings (overlay position/size/opacity, FPS counter,
    /// deadzone, haptics) are read directly by the SDL overlay in
    /// SDL_uikitmetalview.m — no C# involvement.
    /// </summary>
    internal static class LauncherSettings
    {
        private const string DefaultsKey = "CelesteLauncherConfig";

        public static void Start()
        {
            var t = new Thread(ApplyWhenGameReady) { IsBackground = true, Name = "LauncherSettings" };
            t.Start();
        }

        private static void ApplyWhenGameReady()
        {
            try
            {
                string json = ReadConfigJson();
                if (json == null)
                {
                    Console.WriteLine("[LauncherSettings] no CelesteLauncherConfig in NSUserDefaults; using defaults");
                    return;
                }

                // Wait for Celeste.Engine.Instance (static) to exist, max ~90s.
                object engine = null;
                for (int i = 0; i < 360; i++)
                {
                    engine = GetStaticMember("Celeste.Engine", "Instance");
                    if (engine != null)
                    {
                        break;
                    }
                    Thread.Sleep(250);
                }
                if (engine == null)
                {
                    Console.WriteLine("[LauncherSettings] Celeste.Engine.Instance never appeared; skipping");
                    return;
                }
                Thread.Sleep(1000); // let the game finish booting before touching it

                ApplyFpsCap(json, engine);
                ApplyVolumes(json);
                ApplyVSync(json, engine);
                // Disabled: GraphicsDeviceManager.ApplyChanges from this
                // background thread resizes the backbuffer mid-render and
                // correlates with the invisible pause-menu HUD. resolutionScale
                // stays display-only until a main-thread-safe path exists.
                Console.WriteLine("[LauncherSettings] resolutionScale: skipped (unsafe ApplyChanges disabled)");

                Console.WriteLine("[LauncherSettings] done");
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LauncherSettings] fatal (ignored): " + ex.Message);
            }
        }

        private static string ReadConfigJson()
        {
            NSData data = NSUserDefaults.StandardUserDefaults.DataForKey(DefaultsKey);
            if (data == null || data.Length == 0)
            {
                return null;
            }
            return NSString.FromData(data, NSStringEncoding.UTF8);
        }

        // ---------- appliers ----------

        private static void ApplyFpsCap(string json, object engine)
        {
            double? fps = ExtractNumber(json, "fpsCap");
            if (fps == null)
            {
                return;
            }
            try
            {
                if ((int)fps == -1)
                {
                    SetInstanceMember(engine, "IsFixedTimeStep", false);
                    Console.WriteLine("[LauncherSettings] fpsCap: unlimited (IsFixedTimeStep=false)");
                }
                else
                {
                    int f = Math.Max(10, Math.Min(360, (int)fps));
                    var span = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / f);
                    SetInstanceMember(engine, "TargetElapsedTime", span);
                    SetInstanceMember(engine, "IsFixedTimeStep", true);
                    Console.WriteLine("[LauncherSettings] fpsCap: " + f);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LauncherSettings] fpsCap failed: " + ex.Message);
            }
        }

        private static void ApplyVolumes(string json)
        {
            object settings = GetStaticMember("Celeste.Settings", "Instance");
            if (settings == null)
            {
                Console.WriteLine("[LauncherSettings] Celeste.Settings.Instance not found; volumes skipped");
                return;
            }
            SetIfNumber(json, "masterVolume", v => SetInstanceMember(settings, "MasterVolume", Clamp01(v)));
            SetIfNumber(json, "musicVolume", v => SetInstanceMember(settings, "MusicVolume", Clamp01(v)));
            SetIfNumber(json, "sfxVolume", v => SetInstanceMember(settings, "SFXVolume", Clamp01(v)));

            // Persist into Celeste's own settings file so it survives restarts.
            InvokeMethod(settings, "SaveSettings");
            Console.WriteLine("[LauncherSettings] volumes applied");
        }

        private static void ApplyVSync(string json, object engine)
        {
            bool? vsync = ExtractBool(json, "vsync");
            if (vsync == null)
            {
                return;
            }
            // Plain C# field first: always safe from any thread.
            object settings = GetStaticMember("Celeste.Settings", "Instance");
            if (settings != null)
            {
                SetInstanceMember(settings, "VSync", vsync.Value);
            }
            // Best-effort live swap-interval change (graphics calls may be
            // main-thread-only; guarded).
            try
            {
                object gdm = FindGraphicsDeviceManager(engine);
                if (gdm != null)
                {
                    SetInstanceMember(gdm, "SynchronizeWithVerticalRetrace", vsync.Value);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LauncherSettings] live vsync skipped: " + ex.Message);
            }
            Console.WriteLine("[LauncherSettings] vsync: " + vsync.Value);
        }

        private static void ApplyResolutionScale(string json, object engine)
        {
            double? scale = ExtractNumber(json, "resolutionScale");
            if (scale == null || scale <= 0)
            {
                return;
            }
            try
            {
                object gdm = FindGraphicsDeviceManager(engine);
                if (gdm == null)
                {
                    Console.WriteLine("[LauncherSettings] no GraphicsDeviceManager; resolutionScale skipped");
                    return;
                }
                object gfx = GetInstanceMember(engine, "GraphicsDevice");
                double srcW = gfx != null ? GetNestedViewportWidth(gfx) : 1080.0;
                // Not verified on device: backbuffer resize on iOS/Metal may
                // require a window-size change instead. Logged either way.
                int w = (int)(srcW * scale.Value);
                SetInstanceMember(gdm, "PreferredBackBufferWidth", w);
                InvokeMethod(gdm, "ApplyChanges");
                Console.WriteLine("[LauncherSettings] resolutionScale " + scale.Value + " -> backbuffer width " + w);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LauncherSettings] resolutionScale failed (ignored): " + ex.Message);
            }
        }

        private static double GetNestedViewportWidth(object gfx)
        {
            try
            {
                object vp = GetInstanceMember(gfx, "Viewport");
                return Convert.ToDouble(GetInstanceMember(vp, "Width"));
            }
            catch
            {
                return 1080;
            }
        }

        // ---------- reflection helpers ----------

        private static object FindGraphicsDeviceManager(object engine)
        {
            var t = engine.GetType();
            foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public |
                                          System.Reflection.BindingFlags.NonPublic |
                                          System.Reflection.BindingFlags.Instance))
            {
                if (f.FieldType.Name == "GraphicsDeviceManager")
                {
                    return f.GetValue(engine);
                }
            }
            foreach (var p in t.GetProperties(System.Reflection.BindingFlags.Public |
                                              System.Reflection.BindingFlags.NonPublic |
                                              System.Reflection.BindingFlags.Instance))
            {
                if (p.PropertyType.Name == "GraphicsDeviceManager" && p.CanRead)
                {
                    return p.GetValue(engine, null);
                }
            }
            return null;
        }

        private static object GetStaticMember(string typeName, string name)
        {
            // Celeste types live in the referenced Celeste.dll.
            var assemblies = new[] { typeof(Celeste.Celeste).Assembly, typeof(object).Assembly };
            foreach (var a in assemblies)
            {
                var t = a.GetType(typeName);
                if (t == null)
                {
                    continue;
                }
                var f = t.GetField(name, System.Reflection.BindingFlags.Public |
                                        System.Reflection.BindingFlags.NonPublic |
                                        System.Reflection.BindingFlags.Static);
                if (f != null)
                {
                    return f.GetValue(null);
                }
                var p = t.GetProperty(name, System.Reflection.BindingFlags.Public |
                                           System.Reflection.BindingFlags.NonPublic |
                                           System.Reflection.BindingFlags.Static);
                if (p != null)
                {
                    return p.GetValue(null, null);
                }
            }
            return null;
        }

        private static object GetInstanceMember(object obj, string name)
        {
            var t = obj.GetType();
            var f = t.GetField(name, System.Reflection.BindingFlags.Public |
                                    System.Reflection.BindingFlags.NonPublic |
                                    System.Reflection.BindingFlags.Instance);
            if (f != null)
            {
                return f.GetValue(obj);
            }
            var p = t.GetProperty(name, System.Reflection.BindingFlags.Public |
                                       System.Reflection.BindingFlags.NonPublic |
                                       System.Reflection.BindingFlags.Instance);
            return p != null ? p.GetValue(obj, null) : null;
        }

        private static void SetInstanceMember(object obj, string name, object value)
        {
            var t = obj.GetType();
            var f = t.GetField(name, System.Reflection.BindingFlags.Public |
                                    System.Reflection.BindingFlags.NonPublic |
                                    System.Reflection.BindingFlags.Instance);
            if (f != null)
            {
                f.SetValue(obj, Convert.ChangeType(value, f.FieldType));
                return;
            }
            var p = t.GetProperty(name, System.Reflection.BindingFlags.Public |
                                       System.Reflection.BindingFlags.NonPublic |
                                       System.Reflection.BindingFlags.Instance);
            if (p != null && p.CanWrite)
            {
                p.SetValue(obj, Convert.ChangeType(value, p.PropertyType), null);
                return;
            }
            throw new MissingMemberException(t.Name + "." + name);
        }

        private static void InvokeMethod(object obj, string name)
        {
            var m = obj.GetType().GetMethod(name,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (m != null)
            {
                m.Invoke(obj, null);
            }
        }

        // ---------- tolerant JSON extraction (flat top-level keys only) ----------

        private static double? ExtractNumber(string json, string key)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(-?[0-9]+(?:\\.[0-9]+)?)");
            return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : (double?)null;
        }

        private static bool? ExtractBool(string json, string key)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(true|false)");
            return m.Success ? (bool?)bool.Parse(m.Groups[1].Value) : null;
        }

        private static void SetIfNumber(string json, string key, Action<double> apply)
        {
            double? v = ExtractNumber(json, key);
            if (v != null)
            {
                apply(v.Value);
            }
        }

        private static float Clamp01(double v)
        {
            return (float)Math.Max(0.0, Math.Min(1.0, v));
        }
    }
}
