using System;
using Architecte.Mod.Prefabs;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>"dumpPrefabs" / "dumpPrefabsByComponent": write autotest/prefab_dump.txt (AutoTestPrefabDump), in a new
    /// city (default) or at the main menu ("dumpAtMenu"), then finish (or go on with the normal run when
    /// "dumpThenContinue").</summary>
    public partial class AutoTestSystem
    {
        private bool m_Dumped;

        private void RunPrefabDump(string where)
        {
            if (m_Dumped) return;
            m_Dumped = true;
            var req = new AutoTestPrefabDump.Request { AutoPerComponent = m_Options.DumpAutoPerComponent };
            req.ByComponent.AddRange(m_Options.DumpByComponent);
            req.Prefabs.AddRange(m_Options.DumpPrefabs);
            try
            {
                var summary = AutoTestPrefabDump.Run(EntityManager, m_PrefabSystem, req, out var path);
                m_Result.Step("prefabDump", true, $"{where}: {summary} -> {path}");
                m_Result.File(AutoTestPrefabDump.FileName);
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, AutoTestResult.Prefix + "prefab dump failed");
                m_Result.Step("prefabDump", false, $"{where}: {e.GetType().Name}: {e.Message}");
            }
        }

        private void TickDump()
        {
            RunPrefabDump("in a new city");
            if (m_Options.DumpThenContinue) Enter(Phase.Site);
            else Enter(Phase.Finish);
        }
    }
}
