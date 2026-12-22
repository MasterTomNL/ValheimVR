using System;
using System.Reflection;
using HarmonyLib;

namespace ValheimVR
{
    // ---- Joining a crossplay (PlayFab) server. Valheim turns PlayFab Party's own logging off, so a join that never
    // completes only shows up as "ZRpc timeout detected" 30 s later. Turn it on from the start of a join until the
    // network is joined (not longer: it logs every received message). Only with [Debug] JoinLog on.
    static class PartyLog
    {
        static readonly Type Manager = AccessTools.TypeByName("PlayFab.Party.PlayFabMultiplayerManager");
        static readonly FieldInfo Level = Manager != null ? AccessTools.Field(Manager, "_logLevel") : null;

        internal static MethodBase Method(string name)
        {
            return Manager != null && Level != null ? AccessTools.Method(Manager, name) : null;
        }

        internal static void Set(string level)
        {
            try { Level.SetValue(null, Enum.Parse(Level.FieldType, level)); }
            catch (Exception e) { Plugin.Log.LogWarning("PlayFab Party log level: " + e.Message); }
        }
    }

    [HarmonyPatch]
    static class Party_JoinStart
    {
        static bool Prepare() { return PartyLog.Method("JoinNetworkImplStart") != null; }
        static MethodBase TargetMethod() { return PartyLog.Method("JoinNetworkImplStart"); }
        static void Prefix()
        {
            if (!Plugin.JoinLog.Value) return;
            PartyLog.Set("Verbose");
            Plugin.Log.LogInfo("Crossplay join started; PlayFab Party logging on until joined.");
        }
    }

    [HarmonyPatch]
    static class Party_JoinDone
    {
        static bool Prepare() { return PartyLog.Method("AuthenticateLocalUserComplete") != null; }
        static MethodBase TargetMethod() { return PartyLog.Method("AuthenticateLocalUserComplete"); }
        static void Postfix()
        {
            if (!Plugin.JoinLog.Value) return;
            PartyLog.Set("None");
            Plugin.Log.LogInfo("Crossplay network joined.");
        }
    }

    [HarmonyPatch(typeof(ZNet), "RPC_ClientHandshake")]
    static class ZNet_ClientHandshake
    {
        static void Postfix(bool needPassword)
        {
            if (!Plugin.JoinLog.Value) return;
            Plugin.Log.LogInfo("Server handshake received, password needed: " + needPassword + ", dialog showing: " + ZNet.IsPasswordDialogShowing());
        }
    }
}
