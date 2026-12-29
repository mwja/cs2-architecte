using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Game.SceneFlow;
using UnityEngine;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Screenshot without the Gameface UI, the way photo mode does it (PhotoModeUISystem.CaptureScreenshot:
    /// userInterface.view.enabled = false, WaitForEndOfFrame, grab, re-enable). The grab uses
    /// UnityEngine.ScreenCapture.CaptureScreenshotAsTexture and writes a PNG with ImageConversion.</summary>
    public static class AutoTestCapture
    {
        public sealed class Request
        {
            public string Path;
            public bool Done;
            public bool Ok;
            public string Error;
            public int Width, Height;
        }

        /// <summary>Hide (false) or show (true) the UI view. Reflection: UIView lives in Colossal.UI/cohtml and we only
        /// need its 'enabled' switch.</summary>
        public static bool SetUIVisible(bool visible)
        {
            try
            {
                var ui = GameManager.instance?.userInterface;
                if (ui == null) return false;
                var view = ui.GetType().GetProperty("view", BindingFlags.Public | BindingFlags.Instance)?.GetValue(ui);
                if (view == null) return false;
                var p = view.GetType().GetProperty("enabled", BindingFlags.Public | BindingFlags.Instance);
                if (p != null && p.CanWrite) { p.SetValue(view, visible); return true; }
                var f = view.GetType().GetField("enabled", BindingFlags.Public | BindingFlags.Instance);
                if (f != null) { f.SetValue(view, visible); return true; }
            }
            catch (Exception e) { AutoTestResult.Warn("UI toggle failed: " + e.Message); }
            return false;
        }

        /// <param name="keepUI">Grab the frame with the Gameface UI on it (inspector screenshots).</param>
        public static Request Capture(string path, bool keepUI = false)
        {
            var r = new Request { Path = path };
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                GameManager.instance.StartCoroutine(Run(r, keepUI));
            }
            catch (Exception e) { r.Error = e.Message; r.Done = true; }
            return r;
        }

        private static IEnumerator Run(Request r, bool keepUI)
        {
            // The UI is already hidden by the caller one frame before; hide again in case something re-enabled it.
            if (!keepUI) SetUIVisible(false);
            yield return new WaitForEndOfFrame();
            Texture2D tex = null;
            try
            {
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex == null) throw new Exception("CaptureScreenshotAsTexture returned null");
                r.Width = tex.width; r.Height = tex.height;
                var png = tex.EncodeToPNG();
                File.WriteAllBytes(r.Path, png);
                r.Ok = true;
            }
            catch (Exception e)
            {
                r.Error = e.Message;
                try { ScreenCapture.CaptureScreenshot(r.Path); r.Error += " (fell back to ScreenCapture.CaptureScreenshot)"; r.Ok = true; }
                catch (Exception e2) { r.Error += "; fallback failed: " + e2.Message; }
            }
            finally
            {
                if (tex != null) UnityEngine.Object.Destroy(tex);
                r.Done = true;
            }
        }
    }
}
