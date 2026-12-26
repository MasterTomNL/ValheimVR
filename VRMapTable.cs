using HarmonyLib;
using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// No-map worlds: using a cartography table's read switch opens the large map anyway, without your own arrow.
    ///  - Game.m_noMap is what hides the map: Minimap.SetMapMode coerces every mode to None while it is set.
    ///    We lift it for the one SetMapMode(Large) call and put it back straight after (prefix/postfix).
    ///  - The map then closes the normal way: the Map key calls SetMapMode(Small), which m_noMap turns into None.
    ///  - UpdatePlayerMarker re-activates the large-map player arrow every frame, so it is hidden right after.
    /// </summary>
    internal static class VRMapTable
    {
        static Minimap openedOn;      // the Minimap the table-opened map belongs to
        static bool pending;          // the next SetMapMode(Large) call is our table open

        public static bool TableMapOpen => openedOn != null && ReferenceEquals(openedOn, Minimap.instance);
        public static bool Pending => pending;

        /// <summary>Use of the table's read switch: open the large map if the world has the no-map modifier.</summary>
        public static void Open()
        {
            var map = Minimap.instance;
            if (map == null || !Game.m_noMap) return;   // normal world: the Map key works as usual, don't interfere
            pending = true;
            try { map.SetMapMode(Minimap.MapMode.Large); }
            finally { pending = false; }
            if (map.m_mode == Minimap.MapMode.Large) openedOn = map;
        }

        public static void Forget() { openedOn = null; }
    }

    // Using the cartography table (the read switch) opens the map in a no-map world.
    [HarmonyPatch(typeof(Switch), "Interact")]
    static class Switch_Interact_MapTable
    {
        static void Postfix(Switch __instance, Humanoid character, bool hold)
        {
            if (hold || !Plugin.MapTableOpensMap.Value) return;
            if (character != Player.m_localPlayer) return;
            var table = __instance.GetComponentInParent<MapTable>();
            if (table == null || table.m_readSwitch != __instance) return;   // the write switch stays vanilla
            VRMapTable.Open();
        }
    }

    // Game.m_noMap turns every SetMapMode into None. Lift it for the one call that opens the map from the table.
    [HarmonyPatch(typeof(Minimap), "SetMapMode")]
    static class Minimap_SetMapMode_NoMapBypass
    {
        static void Prefix(Minimap.MapMode mode, out bool __state)
        {
            __state = Game.m_noMap;
            if (__state && mode == Minimap.MapMode.Large && VRMapTable.Pending) Game.m_noMap = false;
        }

        static void Postfix(Minimap __instance, bool __state)
        {
            Game.m_noMap = __state;
            if (__instance.m_mode != Minimap.MapMode.Large) VRMapTable.Forget();   // closed (or back to the small map)
        }
    }

    // The table-opened map has no player arrow: UpdatePlayerMarker re-shows it every frame, so hide it right after.
    [HarmonyPatch(typeof(Minimap), "UpdatePlayerMarker")]
    static class Minimap_UpdatePlayerMarker_HideArrow
    {
        static void Postfix(Minimap __instance)
        {
            if (!VRMapTable.TableMapOpen) return;
            if (__instance.m_largeMarker != null) __instance.m_largeMarker.gameObject.SetActive(false);
        }
    }
}
