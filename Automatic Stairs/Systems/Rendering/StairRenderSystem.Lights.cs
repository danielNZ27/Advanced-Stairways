using System.Collections.Generic;
using Game.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Automatic_Stairs
{
    public partial class StairRenderSystem
    {
        private readonly List<Light> m_Lights = new List<Light>();
        private readonly List<(float distance, float3 position, int kind, int tone)> m_Candidates =
            new List<(float, float3, int, int)>();
        private Material[] m_DecorMaterials;
        private bool m_LightError;
        private static Color LampColor(int kind) => kind == 1 ? new Color(0.79f,0.9f,1f) :
            kind == 2 ? new Color(1f,0.68f,0.32f) : new Color(1f,0.88f,0.65f);

        private void AddDecorMaterials(ref Material[] set, int lighting, int appearance)
        {
            if (m_DecorMaterials == null)
            {
                var shader = set[0].shader;
                m_DecorMaterials = new[] {
                    CreateMaterial(shader,new Color(0.15f,0.19f,0.21f)),
                    CreateMaterial(shader,new Color(0.69f,0.42f,0.22f)),
                    CreateMaterial(shader,new Color(0.14f,0.36f,0.16f)),
                    CreateMaterial(shader,new Color(0.43f,0.61f,0.22f)),
                    CreateMaterial(shader,LampColor(1)), CreateMaterial(shader,LampColor(2)),
                    CreateMaterial(shader,LampColor(3))
                };
            }
            System.Array.Resize(ref set, 13);
            for (int i=0; i<5; i++)
                set[8+i] = appearance == 2 ? set[2] :
                    m_DecorMaterials[i == 4 ? 3 + math.max(1,lighting) : i];
        }

        // Pool the nearest lights. An entire city shares this budget, and
        // distant lamps only need their emissive material.
        private void UpdateLights()
        {
            if (m_DecorMaterials == null || m_LightError || m_Frame % 8 != 0) return;
            try
            {
                var planet = World.GetExistingSystemManaged<PlanetarySystem>();
                var sun = planet?.SunLight.light;
                float dusk = sun == null ? 0f : math.saturate((sun.transform.forward.y + 0.10f) * 8f);
                for (int i=1; i<=3; i++)
                    m_DecorMaterials[3+i].SetColor("_EmissiveColor", LampColor(i).linear * (dusk * 650f));
                m_Candidates.Clear();
                if (dusk > 0 && m_Camera.TryGetViewer(out var viewer) && viewer.camera != null)
                {
                    float3 eye = viewer.camera.transform.position;
                    foreach (var v in m_Visuals.Values)
                    {
                        if (v.Appearance != 0 || v.Shape.Lamps == null || !v.Object.activeSelf) continue;
                        foreach (var local in v.Shape.Lamps)
                        {
                            float3 pos = v.Shape.Origin + local;
                            float d = math.distancesq(eye,pos);
                            if (d < 160*160) m_Candidates.Add((d,pos,v.Style.Lighting,v.Style.LampColorIndex));
                        }
                    }
                    m_Candidates.Sort((a,b) => a.distance.CompareTo(b.distance));
                }
                int count = math.min(24,m_Candidates.Count);
                for (int i=0; i<count; i++)
                {
                    if (i == m_Lights.Count)
                    {
                        var obj = new GameObject("Stair lamp");
                        var point = obj.AddComponent<Light>();
                        m_Lights.Add(point);
                        point.type = LightType.Point;
                        point.shadows = LightShadows.None;
                        var hd = obj.GetComponent<HDAdditionalLightData>() ?? obj.AddComponent<HDAdditionalLightData>();
                        hd.EnableShadows(false);
                        hd.SetLightDimmer(1f,0f);
                        hd.fadeDistance = 160;
                    }
                    var lamp = m_Lights[i];
                    var item = m_Candidates[i];
                    lamp.transform.position = item.position;
                    var data = lamp.GetComponent<HDAdditionalLightData>();
                    data.SetRange(item.kind == 3 ? 4.5f : 8f);
                    data.SetColor(LampColor(item.tone));
                    data.SetIntensity(dusk * (item.kind == 3 ? 360f : 2100f), LightUnit.Lumen);
                    lamp.enabled = true;
                }
                for (int i=count; i<m_Lights.Count; i++) m_Lights[i].enabled = false;
            }
            catch (System.Exception error)
            {
                m_LightError = true;
                foreach (var light in m_Lights) if (light != null) light.enabled = false;
                Mod.log.Warn($"Stair lights unavailable: {error}");
            }
        }

        private void DisposeLights()
        {
            foreach (var light in m_Lights) if (light != null) Object.Destroy(light.gameObject);
            m_Lights.Clear();
            if (m_DecorMaterials != null)
                foreach (var material in m_DecorMaterials) Object.Destroy(material);
            m_DecorMaterials = null;
            m_LightError = false;
        }
    }
}
