using HarmonyLib;
using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// Skills, Compendium (texts) and recipe-variant lists spawn their rows with
    /// Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, listRoot): the row is placed at WORLD
    /// position zero and only its anchoredPosition (x/y) is set afterwards. On a flat screen that is harmless,
    /// because the canvas sits at the world origin. In VR the inventory canvas is rendered by our UI camera
    /// at (0, -5000, 0), so every row keeps a local z of ~5000 - thousands of units in front of the canvas
    /// plane: outside the scroll-view mask and past the UI camera's far clip, i.e. invisible although the
    /// list data is there. (The recipe, trophy and achievement lists don't do this: they use the two-argument
    /// Instantiate, which keeps the prefab's local position.)
    /// Reset the local depth of the rows after the list has been filled.
    /// </summary>
    internal static class VRListRowsFix
    {
        public static void Fix(Transform listRoot)
        {
            if (listRoot == null) return;
            int fixedRows = 0;
            for (int i = 0; i < listRoot.childCount; i++)
            {
                var row = listRoot.GetChild(i);
                var p = row.localPosition;
                if (Mathf.Abs(p.z) < 0.001f) continue;
                row.localPosition = new Vector3(p.x, p.y, 0f);
                if (row.localRotation != Quaternion.identity) row.localRotation = Quaternion.identity;
                fixedRows++;
            }
            if (fixedRows > 0)
                Plugin.Log.LogDebug("List rows: reset local depth of " + fixedRows + " row(s) under '" + listRoot.name + "'.");
        }
    }

    [HarmonyPatch(typeof(SkillsDialog), nameof(SkillsDialog.Setup))]
    static class SkillsDialog_Setup_RowDepth
    {
        static void Postfix(SkillsDialog __instance) { VRListRowsFix.Fix(__instance.m_listRoot); }
    }

    [HarmonyPatch(typeof(TextsDialog), nameof(TextsDialog.Setup))]
    static class TextsDialog_Setup_RowDepth
    {
        static void Postfix(TextsDialog __instance) { VRListRowsFix.Fix(__instance.m_listRoot); }
    }

    // Same pattern in the recipe variant picker (shields etc.): it would be empty in VR too.
    [HarmonyPatch(typeof(VariantDialog), nameof(VariantDialog.Setup))]
    static class VariantDialog_Setup_RowDepth
    {
        static void Postfix(VariantDialog __instance) { VRListRowsFix.Fix(__instance.m_listRoot); }
    }
}
