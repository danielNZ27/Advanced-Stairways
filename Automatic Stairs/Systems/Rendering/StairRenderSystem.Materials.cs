using System.Collections.Generic;
using Game.Common;
using Game.Tools;
using Unity.Entities;
using UnityEngine;

namespace Automatic_Stairs
{
    public partial class StairRenderSystem
    {
        private Material[][] m_Materials;
        private Material[][] m_PreviewMaterials;
        private Material[] m_ErrorMaterials;
        private readonly Dictionary<int, Material> m_Finishes = new Dictionary<int, Material>();

        private void UpdateAppearance(Entity entity, Visual visual)
        {
            if (visual.Object == null) return;
            bool preview = EntityManager.HasComponent<Temp>(entity);
            bool visible = !EntityManager.HasComponent<Hidden>(entity) || m_Demolition.Contains(entity);
            if (preview)
            {
                var flags = EntityManager.GetComponentData<Temp>(entity).m_Flags;
                visible &= (flags & (TempFlags.Delete | TempFlags.Hidden)) == 0;
            }
            if (visual.Object.activeSelf != visible) { visual.Object.SetActive(visible); ClipDirty = true; }
            int appearance = !preview ? 0 : EntityManager.HasComponent<Game.Tools.Error>(entity) ? 2 : 1;
            if (visual.Appearance == appearance) return;
            if (appearance == 2) ReportRejectedShape(entity, visual);
            ClipDirty = true;
            var style = visual.Style;
            var baseSet = appearance == 0 ? m_Materials[(int)style.Finish] :
                appearance == 1 ? m_PreviewMaterials[(int)style.Finish] : m_ErrorMaterials;
            var set = new[] { baseSet[0], baseSet[1], baseSet[2], baseSet[3], baseSet[4], baseSet[2], baseSet[3], baseSet[4] };
            if (appearance != 2)
            {
                set[0] = Finish(style.DeckMap, baseSet[0]);
                if (style.DeckMap < 8 && appearance == 0) set[1] = m_Materials[style.DeckMap][1];
                for (int i = 2; i <= 4; i++)
                {
                    set[i] = Finish(style.RailMap, set[i]);
                    set[i + 3] = Finish(style.SupportMap, set[i + 3]);
                }
            }
            if (visual.Shape.Decor != null)
            {
                AddDecorMaterials(ref set, style.LampColorIndex, appearance);
                if (appearance != 2 && style.Furniture != 0) set[9] = Finish(style.FurnitureMap, set[9]);
            }
            if (visual.Shape.LandingTop != null)
            {
                System.Array.Resize(ref set, set.Length+1);
                set[set.Length-1] = appearance == 2 ? set[0] : Finish(visual.Shape.LandingFinish.Map, set[0]);
            }
            if (visual.FarRenderer != null) visual.FarRenderer.sharedMaterials = set;
            visual.Object.GetComponent<MeshRenderer>().sharedMaterials = set;
            visual.Appearance = appearance;
        }

        private Material Finish(int index, Material fallback)
        {
            if (index < 0 || Mod.TextureFolder == null) return fallback;
            if (m_Finishes.TryGetValue(index, out var existing)) return existing ?? fallback;
            Texture2D texture = null;
            try
            {
                var bytes = System.IO.File.ReadAllBytes(System.IO.Path.Combine(Mod.TextureFolder, index + ".png"));
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(texture, bytes, true)) throw new System.IO.InvalidDataException("Bad finish PNG");
                texture.wrapMode = TextureWrapMode.Repeat;
                texture.filterMode = FilterMode.Trilinear;
                texture.anisoLevel = 4;
                var material = CreateMaterial(fallback.shader, Color.white);
                material.SetTexture("_BaseColorMap", texture);
                int family = index / 8;
                if (family == 13 || family == 15 || index == 7) material.SetFloat("_Metallic", 0.62f);
                if (family == 5 || family == 8 || family == 13 || family == 16 || index == 6)
                    material.SetFloat("_Smoothness", 0.52f);
                m_Finishes[index] = material;
                return material;
            }
            catch (System.Exception ex)
            {
                if (texture != null) Object.Destroy(texture);
                m_Finishes[index] = null;
                Mod.log.Warn($"Finish {index} unavailable: {ex.Message}");
                return fallback;
            }
        }

        private bool EnsureMaterials()
        {
            if (m_Materials != null) return true;
            var shader = Shader.Find("HDRP/Lit");
            if (shader == null || !shader.isSupported)
            {
                if (!m_MaterialError)
                    Mod.log.Error("The HDRP/Lit shader is unavailable. Stairs will retain the pedestrian path surface.");
                m_MaterialError = true;
                return false;
            }
            m_MaterialError = false;
            var colors = new[] { new Color(0.58f, 0.58f, 0.56f), new Color(0.46f, 0.51f, 0.57f), new Color(0.68f, 0.42f, 0.22f),
                new Color(0.66f, 0.27f, 0.17f), new Color(0.25f, 0.3f, 0.36f), new Color(0.85f, 0.46f, 0.25f),
                new Color(0.87f, 0.85f, 0.8f), new Color(0.52f, 0.57f, 0.6f) };
            var trims = new[] { new Color(0.78f, 0.76f, 0.69f), new Color(0.63f, 0.67f, 0.70f), new Color(0.78f, 0.54f, 0.32f),
                new Color(0.78f, 0.48f, 0.33f), new Color(0.46f, 0.52f, 0.57f), new Color(0.91f, 0.69f, 0.43f),
                new Color(0.63f, 0.55f, 0.37f), new Color(0.94f, 0.66f, 0.15f) };
            var metal = CreateMaterial(shader, new Color(0.24f, 0.27f, 0.29f));
            var pier = CreateMaterial(shader, new Color(0.48f, 0.49f, 0.48f));
            var wood = CreateMaterial(shader, new Color(0.5f, 0.29f, 0.13f));
            m_Materials = new Material[colors.Length][];
            m_PreviewMaterials = new Material[colors.Length][];
            var preview = CreateMaterial(shader, new Color(0.25f, 0.72f, 0.9f));
            for (int i = 0; i < colors.Length; i++)
            {
                var deck = CreateMaterial(shader, colors[i]);
                var texture = StairTextures.Create((FinishType)i);
                deck.SetTexture("_BaseColorMap", texture);
                if (i == (int)FinishType.Timber) wood.SetTexture("_BaseColorMap", texture);
                if (i == (int)FinishType.Marble) deck.SetFloat("_Smoothness", 0.54f);
                if (i == (int)FinishType.CheckerPlate)
                {
                    deck.SetFloat("_Metallic", 0.57f);
                    deck.SetFloat("_Smoothness", 0.41f);
                }
                m_Materials[i] = new[] { deck, CreateMaterial(shader, trims[i]), metal, pier, wood };
                var sample = CreateMaterial(shader, Color.Lerp(colors[i], new Color(0.25f, 0.72f, 0.9f), 0.55f));
                sample.SetTexture("_BaseColorMap", texture);
                m_PreviewMaterials[i] = new[] { sample, preview, preview, preview, preview };
            }
            var error = CreateMaterial(shader, new Color(0.9f, 0.22f, 0.18f));
            m_ErrorMaterials = new[] { error, error, error, error, error };
            return true;
        }

        private static Material CreateMaterial(Shader shader, Color color)
        {
            var material = new Material(shader) { name = "Stair concrete" };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.18f);
            return material;
        }

        private void DisposeMaterials()
        {
            foreach (var material in m_Finishes.Values)
            {
                if (material == null) continue;
                Object.Destroy(material.GetTexture("_BaseColorMap"));
                Object.Destroy(material);
            }
            if (m_Materials != null)
            {
                foreach (var set in m_Materials)
                {
                    Object.Destroy(set[0].GetTexture("_BaseColorMap"));
                    Object.Destroy(set[0]);
                    Object.Destroy(set[1]);
                }
                Object.Destroy(m_Materials[0][2]);
                Object.Destroy(m_Materials[0][3]);
                Object.Destroy(m_Materials[0][4]);
                foreach (var set in m_PreviewMaterials) Object.Destroy(set[0]);
                Object.Destroy(m_PreviewMaterials[0][1]);
                Object.Destroy(m_ErrorMaterials[0]);
            }
        }
    }
}
