using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;

namespace ValheimVR
{
    /// <summary>
    /// Clean integration for AdaptiveDistance V2.
    ///
    /// The prefix samples SteamVR once per VR tick. The transpiler changes only the two config reads inside
    /// VRManager.Tick:
    ///   Plugin.LodBias.Value        -> AdaptiveDistance.EffectiveLodBias(configured value)
    ///   Plugin.ShadowDistance.Value -> AdaptiveDistance.EffectiveShadowDistance(configured value)
    ///
    /// ConfigEntry.Value is never modified, so BepInEx does not receive per-frame config writes/events.
    /// </summary>
    [HarmonyPatch(typeof(VRManager), "Tick")]
    internal static class VRManager_AdaptiveDistance
    {
        static readonly FieldInfo LodField = AccessTools.Field(typeof(Plugin), "LodBias");
        static readonly FieldInfo ShadowField = AccessTools.Field(typeof(Plugin), "ShadowDistance");
        static readonly MethodInfo ConfigFloatGetter = AccessTools.PropertyGetter(typeof(ConfigEntry<float>), "Value");
        static readonly MethodInfo EffectiveLod = AccessTools.Method(typeof(VRManager_AdaptiveDistance), "ReadEffectiveLod");
        static readonly MethodInfo EffectiveShadow = AccessTools.Method(typeof(VRManager_AdaptiveDistance), "ReadEffectiveShadow");

        static void Prefix()
        {
            AdaptiveDistance.Update();
        }

        static float ReadEffectiveLod(ConfigEntry<float> entry)
        {
            float configured = entry != null ? entry.Value : 0f;
            return AdaptiveDistance.EffectiveLodBias(configured);
        }

        static float ReadEffectiveShadow(ConfigEntry<float> entry)
        {
            float configured = entry != null ? entry.Value : 0f;
            return AdaptiveDistance.EffectiveShadowDistance(configured);
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int lodReplacements = 0;
            int shadowReplacements = 0;

            for (int i = 0; i + 1 < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Ldsfld || code[i + 1].opcode != OpCodes.Callvirt) continue;
                if (!Equals(code[i + 1].operand, ConfigFloatGetter)) continue;

                if (Equals(code[i].operand, LodField))
                {
                    code[i + 1].opcode = OpCodes.Call;
                    code[i + 1].operand = EffectiveLod;
                    lodReplacements++;
                }
                else if (Equals(code[i].operand, ShadowField))
                {
                    code[i + 1].opcode = OpCodes.Call;
                    code[i + 1].operand = EffectiveShadow;
                    shadowReplacements++;
                }
            }

            if (lodReplacements == 0 || shadowReplacements == 0)
                Plugin.Log.LogWarning("Adaptive distance V2 integration incomplete: LodBias replacements=" +
                    lodReplacements + ", ShadowDistance replacements=" + shadowReplacements + ".");
            else
                Plugin.Log.LogDebug("Adaptive distance V2 integrated into VRManager.Tick (LOD reads=" +
                    lodReplacements + ", shadow reads=" + shadowReplacements + ").");

            return code;
        }
    }
}
