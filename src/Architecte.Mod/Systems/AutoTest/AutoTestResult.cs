using System;
using System.Collections.Generic;
using System.IO;
using Architecte.Core.Config;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Step log + ModsData/Architecte/autotest/result.json (rewritten after every step, so a crash still
    /// leaves the steps that completed).</summary>
    public sealed class AutoTestResult
    {
        public const string Prefix = "[Architecte][AutoTest] ";

        private readonly JsonValue m_Root = JsonValue.NewObject();
        private readonly JsonValue m_Steps = JsonValue.NewArray();
        private readonly JsonValue m_Files = JsonValue.NewArray();
        private readonly JsonValue m_Facts = JsonValue.NewObject();
        public int Failures { get; private set; }
        public string RunId { get; }

        public AutoTestResult(string runId, AutoTestOptions options)
        {
            RunId = runId;
            m_Root.Set("runId", JsonValue.Of(runId));
            m_Root.Set("started", JsonValue.Of(DateTime.Now.ToString("s")));
            m_Root.Set("modVersion", JsonValue.Of(typeof(Mod).Assembly.GetName().Version.ToString()));
            m_Root.Set("options", JsonValue.Of(options.ToString()));
            m_Root.Set("status", JsonValue.Of("running"));
            m_Root.Set("steps", m_Steps);
            m_Root.Set("files", m_Files);
            m_Root.Set("facts", m_Facts);
        }

        public static void Info(string msg) => Mod.Log.Info(Prefix + msg);
        public static void Warn(string msg) => Mod.Log.Warn(Prefix + msg);

        public void Step(string name, bool ok, string detail, IEnumerable<string> files = null)
        {
            if (!ok) Failures++;
            var s = JsonValue.NewObject()
                .Set("step", JsonValue.Of(name))
                .Set("status", JsonValue.Of(ok ? "ok" : "FAILED"))
                .Set("time", JsonValue.Of(DateTime.Now.ToString("HH:mm:ss")))
                .Set("detail", JsonValue.Of(detail ?? ""));
            if (files != null)
            {
                var arr = JsonValue.NewArray();
                foreach (var f in files) arr.Add(JsonValue.Of(f));
                s.Set("files", arr);
            }
            m_Steps.Add(s);
            var line = $"STEP {name}: {(ok ? "OK" : "FAILED")} {detail}";
            if (ok) Info(line); else Mod.Log.Error(Prefix + line);
            Write();
        }

        public void Fact(string key, JsonValue value) { m_Facts.Set(key, value); Write(); }
        public void Fact(string key, string value) => Fact(key, JsonValue.Of(value));
        public void Fact(string key, int value) => Fact(key, JsonValue.Of(value));
        public void Fact(string key, bool value) => Fact(key, JsonValue.Of(value));

        public void File(string fileName) { m_Files.Add(JsonValue.Of(fileName)); Write(); }

        public void Finish(string status)
        {
            m_Root.Set("status", JsonValue.Of(status));
            m_Root.Set("failures", JsonValue.Of(Failures));
            m_Root.Set("finished", JsonValue.Of(DateTime.Now.ToString("s")));
            Write();
        }

        public void Write()
        {
            try
            {
                Directory.CreateDirectory(AutoTestOptions.OutputFolder);
                var path = Path.Combine(AutoTestOptions.OutputFolder, "result.json");
                var tmp = path + ".tmp";
                System.IO.File.WriteAllText(tmp, Json.Write(m_Root, true));
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
                System.IO.File.Move(tmp, path);
            }
            catch (Exception e) { Warn("result.json write failed: " + e.Message); }
        }
    }
}
