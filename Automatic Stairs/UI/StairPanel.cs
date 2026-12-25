using System;
using System.Collections.Generic;
using Colossal.UI;
using cohtml.Net;

namespace Automatic_Stairs
{
    internal sealed class StairPanel : IDisposable
    {
        private const string Remove = "(function(){if(window.asRemoveGrips)window.asRemoveGrips();var p=document.getElementById('automatic-stair-options');if(p)p.parentNode.removeChild(p);})();";
        private View m_View;
        private BoundEventHandle m_Handle;
        private string m_Script;
        private int m_Check;
        private bool m_Open, m_Failed, m_Reported;
        internal StairStyle Selection;
        internal StairStyle Edited;
        private StairStyle m_Original;
        private int m_Session;
        private int m_ClipboardAction, m_ClipboardResult;
        private readonly Random m_Random = new Random();
        private bool m_Editing, m_Reload, m_Flat, m_AutoLevel = true, m_CanFurnish = true;
        internal bool CloseRequested { get; private set; }
        internal bool ApplyConnectedDesignRequested;
        internal bool RevertConnectedDesignRequested;
        internal bool ToggleConnectedRequested;
        internal readonly List<(int Group, int Option, int Seed)> ConnectedEdits = new List<(int, int, int)>();
        private int m_ConnectedCount;
        private int m_RandomParts = 31;
        private bool m_RollPending;
        private int ConnectedDesignResult = -1;
        internal int Grip;
        private string m_LastPosition;

        internal void Position(string coordinates)
        {
            if (!m_Open || !m_Editing || m_Failed || coordinates == m_LastPosition) return;
            try
            {
                m_View.ExecuteScript("if(window.asPositionGrips)window.asPositionGrips(" + coordinates + ");");
                m_LastPosition = coordinates;
            }
            catch (Exception ex) { Mod.log.Warn(ex.Message); }
        }

        internal void Resize(StairStyle next)
        {
            if (Edited.Value == next.Value) return;
            Edited = next;
            m_Reload = true;
        }

        internal void Edit(bool editing, StairStyle current, bool flat = false, bool autoLevel = true, bool canFurnish = true)
        {
            m_Editing = editing;
            m_Flat = flat;
            m_AutoLevel = autoLevel;
            m_CanFurnish = canFurnish;
            m_Original = Edited = current;
            m_ClipboardAction = m_ClipboardResult = 0;
            ConnectedDesignResult = -1;
            m_ConnectedCount = 0;
            m_RollPending = false;
            ToggleConnectedRequested = false;
            ConnectedEdits.Clear();
            ApplyConnectedDesignRequested = false;
            RevertConnectedDesignRequested = false;
            CloseRequested = false;
            Grip = 0;
            m_Reload = true;
            m_Session++;
        }

        internal void Update(bool active)
        {
            if (m_Failed || (!active && !m_Open)) return;
            try
            {
                var view = UIManager.defaultUISystem?.defaultUIView?.View;
                if (view == null || !view.IsReadyForBindings()) return;
                if (view != m_View)
                {
                    m_View = view;
                    m_Handle = view.RegisterForEvent("AutomaticStairs.Select", (Action<int, int, int>)Select);
                    m_Open = false;
                }
                if (!active)
                {
                    view.ExecuteScript(Remove);
                    m_Open = false;
                    return;
                }
                if (m_ClipboardAction != 0)
                {
                    try
                    {
                        if (m_ClipboardAction == 13)
                        {
                            UnityEngine.GUIUtility.systemCopyBuffer = (m_Editing ? Edited : Selection).CopyDesign();
                            m_ClipboardResult = 1;
                        }
                        else
                        {
                            var text = UnityEngine.GUIUtility.systemCopyBuffer;
                            bool applied = m_Editing ? Edited.PasteDesign(text) : Selection.PasteDesign(text);
                            if (applied && m_ConnectedCount > 1) ConnectedEdits.Add((14, 0, 0));
                            m_ClipboardResult = applied ? 2 : 3;
                        }
                    }
                    catch (Exception) { m_ClipboardResult = 4; }
                    m_ClipboardAction = 0;
                    m_Reload = true;
                }
                var style = m_Editing ? Edited : Selection;
                if (m_RollPending && m_Open && !m_Reload)
                {
                    // A roll only changes the previews. Keep the checklist,
                    // scroll position and button under the player's cursor.
                    view.ExecuteScript("(function(p){if(p&&p.showRoll)p.showRoll(" +
                        $"{m_Session},{style.Value},{style.Finishes},{style.Decorations}" +
                        ");})(document.getElementById('automatic-stair-options'));");
                }
                m_RollPending = false;
                if (m_Reload && m_Open) { view.ExecuteScript(Remove); m_Open = false; }
                m_Reload = false;
                if (m_Open && ++m_Check % 60 != 0) return;
                if (m_Script == null)
                {
                    using var stream = typeof(StairPanel).Assembly.GetManifestResourceStream("StairPanel.js");
                    using var reader = new System.IO.StreamReader(stream);
                    m_Script = reader.ReadToEnd();
                    using var catalog = new System.IO.StreamReader(typeof(StairPanel).Assembly.GetManifestResourceStream("StairCatalog.json"));
                    m_Script = m_Script.Replace("__CATALOG__", catalog.ReadToEnd());
                }
                view.ExecuteScript(m_Script.Replace("__STYLE__", style.Value.ToString())
                    .Replace("__FINISHES__", style.Finishes.ToString())
                    .Replace("__DECOR__", style.Decorations.ToString())
                    .Replace("__CLIP_RESULT__", m_ClipboardResult.ToString())
                    .Replace("__CONNECTED_RESULT__", ConnectedDesignResult.ToString())
                    .Replace("__CONNECTED_COUNT__", m_ConnectedCount.ToString())
                    .Replace("__RANDOM_PARTS__", m_RandomParts.ToString())
                    .Replace("__FLAT__", m_Flat ? "true" : "false")
                    .Replace("__AUTO_LEVEL__", m_AutoLevel ? "true" : "false")
                    .Replace("__CAN_FURNISH__", m_CanFurnish ? "true" : "false")
                    .Replace("__EDITING__", m_Editing ? "true" : "false").Replace("__SESSION__", m_Session.ToString()));
                m_LastPosition = null;
                m_ClipboardResult = 0;
                ConnectedDesignResult = -1;
                if (!m_Reported) Mod.log.Info("Stair design panel sent to the game UI.");
                m_Reported = true;
                m_Open = true;
            }
            catch (Exception ex)
            {
                m_Failed = true;
                Mod.log.Error($"Could not show the stair style panel: {ex}");
            }
        }

        internal void ConnectedDesignApplied(int count)
        {
            ConnectedDesignResult = count;
            m_Reload = true;
        }

        internal void ConnectedSelection(int count)
        {
            m_ConnectedCount = count;
            m_Reload = true;
            Grip = 0;
        }

        private void Select(int session, int group, int option)
        {
            if (!m_Open || session != m_Session || CloseRequested) return;
            if (group == 17 && (!m_Editing || (m_Flat && option == (int)StairMode.Stairs))) return;
            if (group == 13 || group == 14) { m_ClipboardAction = group; return; }
            if (group == 18 && m_Editing)
            {
                if (option == 0) ApplyConnectedDesignRequested = true;
                else if (option == 1) ToggleConnectedRequested = true;
                return;
            }
            if (group == 12)
            {
                if (option < 1 || option > 31) return;
                m_RandomParts = option;
                m_RollPending = true;
            }
            if (group == 7 && m_Editing) { Grip = option; return; }
            int before = (m_Editing ? Edited : Selection).WidthIndex;
            int seed = group == 12 ? m_Random.Next() : 0;
            if (!m_Editing) Selection.ApplyEdit(group, option, seed, false);
            else if (group == 3 && option == 0)
            {
                Edited = m_Original;
                ConnectedEdits.Clear();
                ApplyConnectedDesignRequested = false;
                RevertConnectedDesignRequested = true;
                m_ClipboardAction = 0;
                m_Reload = true;
            }
            else if (group == 3 && option == 1) CloseRequested = true;
            else
            {
                Edited.ApplyEdit(group, option, seed, m_Flat);
                if (m_ConnectedCount > 1 && (group != 4 || Edited.WidthIndex == option))
                    ConnectedEdits.Add((group, option, seed));
            }
            var style = m_Editing ? Edited : Selection;
            if (group == 4 && style.WidthIndex == before && option != before) m_Reload = true;
            Mod.log.Info($"Stair selection: {style.Rail}, {style.Finish}, {style.Support}, {style.Width:F1} m, support spacing {style.SupportSpacing} m (0 = ends).");
        }

        public void Dispose()
        {
            try
            {
                if (m_View != null && m_View.IsReadyForBindings())
                {
                    if (m_Open) m_View.ExecuteScript(Remove);
                    m_View.UnregisterFromEvent(m_Handle);
                }
            }
            catch (Exception ex) { Mod.log.Warn($"Stair panel closed with the game UI: {ex.Message}"); }
            m_View = null;
            m_Open = false;
        }
    }
}
