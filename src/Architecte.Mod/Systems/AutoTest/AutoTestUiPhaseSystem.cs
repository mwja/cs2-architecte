using System;
using System.Collections.Generic;
using Game;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Runs AutoTest actions in the UIUpdate phase, where UI code like <c>NameSystem.SetCustomName</c> runs
    /// (it creates an EndFrameBarrier command buffer, which the game only allows after AllowBarrier in the main loop;
    /// AutoTestSystem itself runs too early for that). Idle unless something is queued.</summary>
    public partial class AutoTestUiPhaseSystem : GameSystemBase
    {
        private static readonly Queue<Action> s_Queue = new Queue<Action>();

        public static void Run(Action action) => s_Queue.Enqueue(action);

        protected override void OnUpdate()
        {
            while (s_Queue.Count > 0)
            {
                var a = s_Queue.Dequeue();
                try { a(); }
                catch (Exception e) { Mod.Log.Warn(e, "[Architecte] AutoTest UI-phase action failed"); }
            }
        }
    }
}
