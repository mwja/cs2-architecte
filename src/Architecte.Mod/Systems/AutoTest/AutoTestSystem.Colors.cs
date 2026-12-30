using System;
using System.Linq;
using Colossal.Entities;
using Game.Common;

using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Game.UI.InGame;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Transform = Game.Objects.Transform;
using Color = UnityEngine.Color;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "colorPanel" (Assets/ColorMasks): the selected-building panel of one of our buildings
    /// (vanilla VisualCustomizeSection, Recolor's section), then a custom wall colour written the way the vanilla
    /// section writes it (CustomMeshColor[0], component enabled, BatchesUpdated), shot without and with the panel.</summary>
    public partial class AutoTestSystem
    {
        /// <summary>Custom colour for channel 0 in the "colorPanel" check.</summary>
        private static readonly Color s_CustomWall = new Color(1f, 0f, 1f, 1f);

        private Shot PanelShot(string name, Entity b, bool keepUI)
        {
            var t = EntityManager.GetComponentData<Transform>(b);
            var prefab = EntityManager.GetComponentData<PrefabRef>(b).m_Prefab;
            var h = EntityManager.HasComponent<ObjectGeometryData>(prefab) ? EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Size.y : 20f;
            var lot = EntityManager.HasComponent<BuildingData>(prefab) ? EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize : new int2(4, 4);
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z)) - 15f;
            return new Shot
            {
                Name = $"{name}_{PrefabName(b)}", Pivot = t.m_Position + new float3(0f, h * 0.4f, 0f), Yaw = yaw, Pitch = 40f,
                Zoom = math.clamp(math.max(lot.x * 8f, h) * 2.2f + 30f, 60f, 400f), KeepUI = keepUI,
            };
        }

        /// <summary>Clicks the selected-building panel's second tab (the visual tab, where the vanilla "customize
        /// colours" section and Recolor's section sit): the second of the small buttons in one row near the panel's top.</summary>
        private const string ClickVisualTabJs =
            "(function(){var bs=document.querySelectorAll('button');var rows={};for(var i=0;i<bs.length;i++){var r=bs[i].getBoundingClientRect();" +
            "if(r.top>=100&&r.bottom<=180&&r.left<800&&r.width>20&&r.width<90){var k=Math.round(r.top);(rows[k]=rows[k]||[]).push({b:bs[i],x:r.left});}}" +
            "function fire(el,t){var ev;try{ev=new MouseEvent(t,{bubbles:true,cancelable:true,button:0});}catch(e){ev=document.createEvent('MouseEvents');" +
            "ev.initMouseEvent(t,true,true,window,0,0,0,0,0,false,false,false,false,0,null);}el.dispatchEvent(ev);}" +
            "for(var k in rows){var a=rows[k];if(a.length>=2){a.sort(function(p,q){return p.x-q.x;});var b=a[1].b;" +
            "fire(b,'mousedown');fire(b,'mouseup');fire(b,'click');return;}}})();";

        private void QueueColorPanelShots(Entity b)
        {
            if (b == Entity.Null || !EntityManager.Exists(b) || !EntityManager.HasComponent<Transform>(b)) return;
            var s1 = PanelShot("colorpanel", b, true);
            s1.Before = () => ProtectedUiOn(b);
            s1.AtCapture = () => LogColorPanel("colorPanel.before", b);
            m_Shots.Enqueue(s1);
            var s1b = PanelShot("colorpanel_tab2", b, true);
            s1b.Before = () => AutoTestCapture.RunScript(ClickVisualTabJs);
            m_Shots.Enqueue(s1b);
            var s2 = PanelShot("colorcustom", b, false);
            s2.Before = () => { ProtectedUiOff(); SetCustomWall(b); };
            m_Shots.Enqueue(s2);
            var s3 = PanelShot("colorcustom_panel", b, true);
            s3.Before = () => ProtectedUiOn(b);
            s3.AtCapture = () => LogColorPanel("colorPanel.custom", b);
            m_Shots.Enqueue(s3);
            var s3b = PanelShot("colorcustom_panel_tab2", b, true);
            s3b.Before = () => AutoTestCapture.RunScript(ClickVisualTabJs);
            s3b.AtCapture = () => ProtectedUiOff();
            m_Shots.Enqueue(s3b);
        }

        /// <summary>After the reload: the custom wall colour must still be there.</summary>
        private void QueueColorReloadShot(Entity b)
        {
            if (b == Entity.Null || !EntityManager.Exists(b) || !EntityManager.HasComponent<Transform>(b)) return;
            var s = PanelShot("reload_colorcustom", b, false);
            s.AtCapture = () =>
            {
                var ok = EntityManager.HasBuffer<CustomMeshColor>(b) && EntityManager.IsComponentEnabled<CustomMeshColor>(b)
                         && EntityManager.GetBuffer<CustomMeshColor>(b, true).Length > 0
                         && EntityManager.GetBuffer<CustomMeshColor>(b, true)[0].m_ColorSet.m_Channel0 == s_CustomWall;
                m_Result.Step("colorPanel.afterReload", ok, $"{PrefabName(b)} {AutoTestColors.Describe(EntityManager, m_PrefabSystem, b)}");
            };
            m_Shots.Enqueue(s);
        }

        private void SetCustomWall(Entity b)
        {
            if (!EntityManager.HasBuffer<CustomMeshColor>(b) || !EntityManager.TryGetBuffer(b, true, out DynamicBuffer<MeshColor> mc) || mc.Length == 0)
            {
                m_Result.Step("colorPanel.setCustom", false, $"{PrefabName(b)} has no MeshColor/CustomMeshColor: {AutoTestColors.Describe(EntityManager, m_PrefabSystem, b)}");
                return;
            }
            var set = mc[0].m_ColorSet;
            set.m_Channel0 = s_CustomWall;
            var buf = EntityManager.GetBuffer<CustomMeshColor>(b);
            if (buf.Length == 0) buf.Add(new CustomMeshColor { m_ColorSet = set });
            else buf[0] = new CustomMeshColor { m_ColorSet = set };
            EntityManager.SetComponentEnabled<CustomMeshColor>(b, true);
            EntityManager.AddComponent<BatchesUpdated>(b);
            m_Result.Step("colorPanel.setCustom", true, $"{PrefabName(b)} channel 0 -> magenta, channels 1/2 kept");
        }

        private void LogColorPanel(string step, Entity b)
        {
            var section = World.GetExistingSystemManaged<VisualCustomizeSection>();
            var selected = World.GetOrCreateSystemManaged<SelectedInfoUISystem>().selectedEntity;
            var recolor = new System.Collections.Generic.List<string>();
            var sip = new System.Collections.Generic.List<string>();
            var systems = World.Systems;
            for (var i = 0; i < systems.Count; i++)
            {
                var t = systems[i].GetType();
                if (t.Namespace == null || !t.Namespace.StartsWith("Recolor", StringComparison.Ordinal)) continue;
                recolor.Add(t.Name);
                if (systems[i] is InfoSectionBase sec) sip.Add($"{t.Name} visible={sec.visible}");
            }
            var visible = section != null && section.visible;
            // Recolor (setting "hide the vanilla colour customization panel") hides the vanilla section in favour of its own.
            m_Result.Step(step, selected == b && (visible || sip.Any(x => x.EndsWith("visible=True", StringComparison.Ordinal))),
                $"selected {selected.Index}:{selected.Version} (building {b.Index}:{b.Version}); vanilla VisualCustomizeSection visible={visible}; " +
                $"Recolor systems loaded {recolor.Count} (selected-info: {string.Join(",", sip)}); {AutoTestColors.Describe(EntityManager, m_PrefabSystem, b)}");
        }
    }
}
