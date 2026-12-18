using System;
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
        private readonly Random m_Random = new Random();
        private bool m_Editing, m_Reload;
        internal bool CloseRequested { get; private set; }
        internal bool FixRequested;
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

        internal void Edit(bool editing, StairStyle current)
        {
            m_Editing = editing;
            m_Original = Edited = current;
            CloseRequested = false;
            FixRequested = false;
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
                var style = m_Editing ? Edited : Selection;
                view.ExecuteScript(m_Script.Replace("__STYLE__", style.Value.ToString())
                    .Replace("__FINISHES__", style.Finishes.ToString())
                    .Replace("__EDITING__", m_Editing ? "true" : "false").Replace("__SESSION__", m_Session.ToString()));
                m_LastPosition = null;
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

        private void Select(int session, int group, int option)
        {
            if (!m_Open || session != m_Session || CloseRequested) return;
            if (group == 12)
            {
                if (m_Editing) Edited.Randomize(m_Random);
                else Selection.Randomize(m_Random);
                m_Reload = true;
                return;
            }
            if (group == 7 && m_Editing) { Grip = option; return; }
            if (group == 8 && m_Editing) FixRequested = true;
            int before = (m_Editing ? Edited : Selection).WidthIndex;
            if (!m_Editing) Selection.Select(group, option);
            else if (group == 3 && option == 0) { Edited = m_Original; m_Reload = true; }
            else if (group == 3 && option == 1) CloseRequested = true;
            else Edited.Select(group, option);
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
