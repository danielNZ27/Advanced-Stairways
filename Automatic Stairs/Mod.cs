using System.Collections.Generic;
using System.IO;
using Colossal.Localization;
using Colossal.Logging;
using Colossal.UI;
using Game;
using Game.Modding;
using Game.Prefabs;
using Game.SceneFlow;

namespace Automatic_Stairs
{
    public sealed class Mod : IMod
    {
        internal static readonly ILog log = LogManager.GetLogger("Automatic_Stairs.Mod").SetShowsErrorsInUI(false);
        internal const string AssetName = "AutomaticStairs_PedestrianStairs";
        private const string Host = "automaticstairs";
        internal static string Icon { get; private set; }
        internal static string TextureFolder { get; private set; }

        // The game allocates IMod with GetUninitializedObject, skipping instance initializers.
        private static readonly MemorySource English = new MemorySource(new Dictionary<string, string>
        {
            [$"Assets.NAME[{AssetName}]"] = "Paths Enhanced",
            [$"Assets.DESCRIPTION[{AssetName}]"] = "Draw pedestrian paths, stairs and overpasses. Choose Auto, Stairs or Overpass/Path for each section."
        });

        public void OnLoad(UpdateSystem updateSystem)
        {
            var game = GameManager.instance;
            if (game.modManager.TryGetExecutableAsset(this, out var asset))
            {
                var folder = Path.Combine(Path.GetDirectoryName(asset.path), "Icons");
                TextureFolder = Path.Combine(folder, "Finishes");
                if (UIManager.defaultUISystem != null && File.Exists(Path.Combine(folder, "PathsEnhanced.png")))
                {
                    UIManager.defaultUISystem.AddHostLocation(Host, folder, false);
                    Icon = "coui://" + Host + "/PathsEnhanced.png";
                }
            }

            foreach (var locale in game.localizationManager.GetSupportedLocales())
                game.localizationManager.AddSource(locale, English);

            updateSystem.UpdateBefore<StairPrefabSystem, PrefabInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
            updateSystem.UpdateAfter<StairSurfaceSystem, NetInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
            updateSystem.UpdateBefore<StairCourseSystem, Game.Tools.GenerateNodesSystem>(SystemUpdatePhase.Modification1);
            updateSystem.UpdateBefore<StairCurveSystem, Game.Net.CompositionSelectSystem>(SystemUpdatePhase.Modification3);
            updateSystem.UpdateAfter<StairJunctionSystem, Game.Net.GeometrySystem>(SystemUpdatePhase.Modification4);
            updateSystem.UpdateAfter<StairRenderSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
            updateSystem.UpdateBefore<PathFurnitureSystem, Game.Simulation.HumanMoveSystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateBefore<StairClipSystem, Game.Simulation.TerrainSystem>(SystemUpdatePhase.ModificationEnd);
            updateSystem.UpdateAfter<StairClipCleanup, Game.Simulation.TerrainSystem>(SystemUpdatePhase.ModificationEnd);
            log.Info("Loading Stairs.");
        }

        public void OnDispose()
        {
            if (Icon != null)
            {
                UIManager.defaultUISystem?.RemoveHostLocation(Host);
                Icon = null;
            }
            var manager = GameManager.instance.localizationManager;
            foreach (var locale in manager.GetSupportedLocales())
                manager.RemoveSource(locale, English);
        }
    }
}


