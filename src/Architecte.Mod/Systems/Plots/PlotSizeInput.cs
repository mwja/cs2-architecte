#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Input;

namespace Architecte.Mod.Systems.Plots
{
    /// <summary>Mouse-wheel actions that resize the plot being placed: Ctrl + wheel = depth, Alt + wheel = width (the
    /// same modifiers as Platter, so the habit carries over). Shift + wheel is not usable: it is the vanilla object
    /// tool's "Precise Rotation", and a mod action bound to the same control is disabled by the game's conflict
    /// resolution (InputConflictResolution: built-in actions win).
    ///
    /// Mod key bindings (ModSetting + SettingsUIMouseBinding) cannot bind the wheel (BindingMouse has buttons only), so
    /// the actions are built like Platter's: a copy of the vanilla "Tool/Precise Rotation" mouse composite (an axis on
    /// &lt;Mouse&gt;/scroll/y) with other modifiers, added through the internal InputManager.AddActions. The vanilla
    /// composite is copied, never changed. Unused modifiers get the game's prohibition processor, so plain wheel zoom
    /// and Shift + wheel rotation don't fire together with these, and the camera zoom ignores Ctrl / Alt + wheel.
    /// Not rebindable in Options (shown as text there). Main thread; call <see cref="Register"/> once at load.</summary>
    public static class PlotSizeInput
    {
        public const string MapName = "Architecte.PlotSize";
        public const string DepthActionName = "PlotDepthScroll";
        public const string WidthActionName = "PlotWidthScroll";

        public static ProxyAction? Depth { get; private set; }
        public static ProxyAction? Width { get; private set; }

        public static bool Registered => Depth != null && Width != null;

        public static void Register()
        {
            if (Registered) return;
            try
            {
                var im = InputManager.instance;
                var source = im?.FindAction("Tool", "Precise Rotation");
                if (im == null || source == null) { Mod.Log.Warn("[Architecte] Plot size wheel: vanilla 'Tool/Precise Rotation' not found; Ctrl/Alt + wheel resizing is off"); return; }
                var add = typeof(InputManager).GetMethod("AddActions", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var sourceField = typeof(ProxyComposite).GetField("m_Source", BindingFlags.Instance | BindingFlags.NonPublic);
                if (add == null || sourceField == null) { Mod.Log.Warn("[Architecte] Plot size wheel: InputManager.AddActions / ProxyComposite.m_Source not found (game update?); resizing with the wheel is off"); return; }
                var infos = new[]
                {
                    Build(source, sourceField, DepthActionName, ("ctrl", "<Keyboard>/ctrl")),
                    Build(source, sourceField, WidthActionName, ("alt", "<Keyboard>/alt")),
                };
                if (infos.Any(i => i.m_Composites.Count == 0)) { Mod.Log.Warn("[Architecte] Plot size wheel: 'Precise Rotation' has no mouse binding; resizing with the wheel is off"); return; }
                add.Invoke(im, new object[] { infos });
                Depth = im.FindAction(MapName, DepthActionName);
                Width = im.FindAction(MapName, WidthActionName);
                if (Depth != null) Depth.shouldBeEnabled = false;
                if (Width != null) Width.shouldBeEnabled = false;
                Mod.Log.Info($"[Architecte] Plot size wheel actions: depth {(Depth != null ? "ok" : "missing")}, width {(Width != null ? "ok" : "missing")}");
            }
            catch (Exception e)
            {
                Mod.Log.Warn(e, "[Architecte] Plot size wheel: registering the actions failed; resizing with the wheel is off");
                Depth = Width = null;
            }
        }

        private static ProxyAction.Info Build(ProxyAction source, FieldInfo sourceField, string name, params (string name, string path)[] modifiers)
        {
            var composites = new List<ProxyComposite.Info>();
            foreach (var kv in source.composites)
            {
                if (kv.Key != InputManager.DeviceType.Mouse) continue;
                var vanilla = (CompositeInstance)sourceField.GetValue(kv.Value);
                // A copy: Platter sets builtIn = false on the vanilla instance itself.
                var copy = new CompositeInstance(vanilla.parameters, vanilla.usages.parameters) { builtIn = false };
                copy.interactions.AddRange(vanilla.interactions);
                // Without "Invert", wheel up reads positive (= bigger).
                copy.processors.AddRange(vanilla.processors.Where(p => !string.Equals(p.name, "Invert", StringComparison.OrdinalIgnoreCase)));
                var bindings = kv.Value.bindings.Values.Select(b => b.Copy().WithModifiers(modifiers.Select(m => new ProxyModifier
                {
                    m_Component = b.component,
                    m_Name = m.name,
                    m_Path = m.path,
                }).ToList())).ToList();
                composites.Add(new ProxyComposite.Info { m_Device = kv.Key, m_Source = copy, m_Bindings = bindings });
            }
            return new ProxyAction.Info { m_Name = name, m_Map = MapName, m_Type = ActionType.Axis, m_Composites = composites };
        }

        /// <summary>Turns the actions on only while plots are placed (otherwise Ctrl/Alt + wheel stay free).</summary>
        public static void SetEnabled(bool on)
        {
            if (Depth != null && Depth.shouldBeEnabled != on) Depth.shouldBeEnabled = on;
            if (Width != null && Width.shouldBeEnabled != on) Width.shouldBeEnabled = on;
        }

        /// <summary>Wheel steps this frame: +1 (wheel up = bigger), -1, or 0.</summary>
        public static WheelStep Read()
        {
            return new WheelStep(Step(Width), Step(Depth));
        }

        private static int Step(ProxyAction? a)
        {
            if (a == null || !a.enabled || !a.IsInProgress()) return 0;
            var v = a.ReadValue<float>();
            return v > 0f ? 1 : v < 0f ? -1 : 0;
        }

        public readonly struct WheelStep
        {
            public readonly int Width, Depth;
            public WheelStep(int w, int d) { Width = w; Depth = d; }
            public bool Any => Width != 0 || Depth != 0;
        }
    }
}
