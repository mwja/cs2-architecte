using System.Globalization;
using System.Text;
using Colossal.Entities;
using Game.Prefabs;
using Game.Rendering;
using Unity.Entities;
using UnityEngine;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Colour variation state of a placed building (Assets/ColorMasks): its MeshColor and CustomMeshColor
    /// buffers and its prefab mesh's colour variation sets, for the "colorTest" check of the control mask semantics.</summary>
    public static class AutoTestColors
    {
        public static string Describe(EntityManager em, PrefabSystem ps, Entity building)
        {
            var sb = new StringBuilder("colours: ");
            if (em.TryGetBuffer(building, true, out DynamicBuffer<MeshColor> mc))
            {
                sb.Append("MeshColor[").Append(mc.Length).Append(']');
                for (var i = 0; i < mc.Length && i < 4; i++)
                    sb.Append(i == 0 ? " " : "; ").Append(Set(mc[i].m_ColorSet));
            }
            else sb.Append("no MeshColor");
            if (em.TryGetBuffer(building, true, out DynamicBuffer<CustomMeshColor> cmc))
                sb.Append(" | CustomMeshColor[").Append(cmc.Length).Append("] ").Append(em.IsComponentEnabled<CustomMeshColor>(building) ? "enabled" : "disabled")
                  .Append(cmc.Length > 0 ? " " + Set(cmc[0].m_ColorSet) : "");
            else sb.Append(" | no CustomMeshColor");
            if (em.TryGetComponent(building, out PrefabRef pr) && em.TryGetBuffer(pr.m_Prefab, true, out DynamicBuffer<SubMesh> subs))
                for (var i = 0; i < subs.Length; i++)
                    if (em.TryGetBuffer(subs[i].m_SubMesh, true, out DynamicBuffer<ColorVariation> cv))
                    {
                        var name = ps.TryGetPrefab(subs[i].m_SubMesh, out PrefabBase mp) ? mp.name : "?";
                        sb.Append(" | mesh ").Append(name).Append(": ").Append(cv.Length).Append(" set(s)");
                        if (cv.Length > 0) sb.Append(", first ").Append(Set(cv[0].m_ColorSet)).Append($" hsv±{cv[0].m_HueRange}/{cv[0].m_SaturationRange}/{cv[0].m_ValueRange} external {cv[0].m_ExternalChannel0}/{cv[0].m_ExternalChannel1}/{cv[0].m_ExternalChannel2}");
                        break;
                    }
            return sb.ToString();
        }

        private static string Set(ColorSet s) => $"[{C(s.m_Channel0)} {C(s.m_Channel1)} {C(s.m_Channel2)}]";
        private static string C(Color c) => "#" + ColorUtility.ToHtmlStringRGBA(c).ToLowerInvariant();
    }
}
