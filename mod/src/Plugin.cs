// BepInEx 5 entry point: Harmony patches that forward to ApHooks. Each patch is applied on its own, so one
// failure is logged instead of disabling the whole mod.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[BepInPlugin(Guid, "Megabyte Punch Archipelago", ApHooks.ModVersion)]
public class ApPlugin : BaseUnityPlugin
{
    public const string Guid = "archipelago.megabytepunch";
    public const int ExpectedHooks = 26;
    static bool patched;

    void Awake()
    {
        if (patched) return;
        patched = true;
        Harmony h = new Harmony(Guid);
        int ok = 0;
        List<string> failed = new List<string>();
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        Type gh = typeof(GameHandler), ss = typeof(SaveScript), ls = typeof(LevelScript), ah = typeof(AchievementHandler);

        Try(h, "GameHandler.StartLoadScene", gh.GetMethod("StartLoadScene", All, null, new Type[] { typeof(string), typeof(GameState), typeof(float) }, null), "StartLoadScene_Prefix", null, ref ok, failed);
        Try(h, "GameHandler.LoadScene", gh.GetMethod("LoadScene", All, null, new Type[] { typeof(string) }, null), "LoadScene_Prefix", null, ref ok, failed);
        Try(h, "GameHandler.LoadNext", gh.GetMethod("LoadNext", All), "LoadNext_Prefix", null, ref ok, failed);
        Try(h, "SaveScript.loadSaveFile", ss.GetMethod("loadSaveFile", All), null, "SavePath_Transpiler", ref ok, failed);
        Try(h, "SaveScript.WriteSaveFile", ss.GetMethod("WriteSaveFile", All), null, "SavePath_Transpiler", ref ok, failed);
        Try(h, "SaveScript.CloudSaveFileExists", ss.GetMethod("CloudSaveFileExists", All), "CloudExists_Prefix", null, ref ok, failed);
        Try(h, "SaveScript.WriteToCloud", ss.GetMethod("WriteToCloud", All), "Skip_Prefix", null, ref ok, failed);
        Try(h, "SaveScript.AddPartToCollection", ss.GetMethod("AddPartToCollection", All), "AddPart_Prefix", null, ref ok, failed);
        Try(h, "SaveScript.SaveColorCollected", ss.GetMethod("SaveColorCollected", All), "SaveColor_Prefix", null, ref ok, failed);
        Try(h, "LevelScript.PrintBlock", ls.GetMethod("PrintBlock", All), null, "Capsule_Transpiler", ref ok, failed);
        Try(h, "LevelScript.DestroyBlock", ls.GetMethod("DestroyBlock", All, null, new Type[] { typeof(int), typeof(int) }, null), "DestroyBlock_Prefix", null, ref ok, failed);
        Try(h, "InventoryAbilityScript.AddMe", typeof(InventoryAbilityScript).GetMethod("AddMe", All, null, new Type[] { typeof(WorldBodyPartScript) }, null), "WorldPickup_Prefix", null, ref ok, failed);
        Try(h, "LevelCompleteGUIScript.InitLevelComplete", typeof(LevelCompleteGUIScript).GetMethod("InitLevelComplete", All), "LevelReward_Prefix", null, ref ok, failed);
        Try(h, "AchievementHandler.GetAchievement", ah.GetMethod("GetAchievement", All), "GetAchievement_Prefix", null, ref ok, failed);
        Try(h, "AchievementHandler.SetAchievement", ah.GetMethod("SetAchievement", All), "SetAchievement_Prefix", null, ref ok, failed);
        Try(h, "GameHandler.CompleteTournamentRound", gh.GetMethod("CompleteTournamentRound", All), "TournamentRound_Prefix", null, ref ok, failed);
        Try(h, "WinCeremonyScript.CreateTournamentComplete", CoroutineBody(typeof(WinCeremonyScript), "CreateTournamentComplete"), null, "TournamentPrize_Transpiler", ref ok, failed);
        Try(h, "DynamicObject.Die", typeof(DynamicObject).GetMethod("Die", All), "Die_Prefix", null, ref ok, failed);
        TryPostfix(h, "BaseHit.DmgAmount", typeof(BaseHit).GetMethod("DmgAmount", All), "DmgAmount_Postfix", ref ok, failed);
        TryPostfix(h, "Controls.GetMoveAxis", typeof(Controls).GetMethod("GetMoveAxis", All, null, new Type[] { typeof(int) }, null), "MoveAxis_Postfix", ref ok, failed);
        Try(h, "LevelScript.PickObjToDrop", ls.GetMethod("PickObjToDrop", All), "ChestPick_Prefix", null, ref ok, failed);
        Try(h, "FamilyScript.PickBodyPart", typeof(FamilyScript).GetMethod("PickBodyPart", All), "EnemyPick_Prefix", null, ref ok, failed);
        TryPostfix(h, "ShopAbilityScript.PickParts", typeof(ShopAbilityScript).GetMethod("PickParts", All), "ShopPick_Postfix", ref ok, failed);
        TryPostfix(h, "ShopAbilityScript.Start", typeof(ShopAbilityScript).GetMethod("Start", All | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null), "ShopStart_Postfix", ref ok, failed);
        Try(h, "ShopAbilityScript.Buy", typeof(ShopAbilityScript).GetMethod("Buy", All), null, "ShopBuy_Transpiler", ref ok, failed);
        Try(h, "AchievementHandler.UpdateUserStat", ah.GetMethod("UpdateUserStat", All, null, new Type[] { typeof(AchievementHandler.Steam_User_Stat), typeof(int) }, null), "UserStat_Prefix", null, ref ok, failed);

        if (failed.Count == 0) Logger.LogInfo("[AP] all " + ok + "/" + ExpectedHooks + " hooks applied");
        else Logger.LogError("[AP] " + ok + "/" + ExpectedHooks + " hooks applied; FAILED: " + string.Join(", ", failed.ToArray()));
        ApHooks.Boot();
    }

    void Try(Harmony h, string label, MethodBase target, string prefix, string transpiler, ref int ok, List<string> failed)
    {
        try
        {
            if (target == null) throw new MissingMethodException(label);
            h.Patch(target,
                prefix == null ? null : new HarmonyMethod(typeof(ApPlugin).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)),
                null,
                transpiler == null ? null : new HarmonyMethod(typeof(ApPlugin).GetMethod(transpiler, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)));
            ok++;
        }
        catch (Exception e)
        {
            failed.Add(label);
            Logger.LogError("[AP] could not patch " + label + ": " + e);
        }
    }

    // MoveNext of the compiler-generated iterator class behind a coroutine method
    static MethodBase CoroutineBody(Type owner, string method)
    {
        foreach (Type t in owner.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
            if (t.Name.IndexOf(method, StringComparison.Ordinal) >= 0)
                return t.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return null;
    }

    // patches
    static void TournamentRound_Prefix(bool humanWon) { ApHooks.OnTournamentRound(humanWon); }

    // tournament prize pick: "first prize not in the collection" -> "first prize whose check is not sent yet"
    static IEnumerable<CodeInstruction> TournamentPrize_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo vanilla = typeof(SaveScript).GetMethod("HasPart");
        MethodInfo hook = typeof(ApHooks).GetMethod("TournamentPrizeTaken");
        int n = 0;
        foreach (CodeInstruction ci in instructions)
        {
            if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && object.Equals(ci.operand, vanilla)) { ci.operand = hook; n++; }
            yield return ci;
        }
        if (n == 0) throw new Exception("SaveScript.HasPart call not found");
    }

    void TryPostfix(Harmony h, string label, MethodBase target, string postfix, ref int ok, List<string> failed)
    {
        try
        {
            if (target == null) throw new MissingMethodException(label);
            h.Patch(target, null, new HarmonyMethod(typeof(ApPlugin).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)));
            ok++;
        }
        catch (Exception e)
        {
            failed.Add(label);
            Logger.LogError("[AP] could not patch " + label + ": " + e);
        }
    }

    static void Die_Prefix(DynamicObject __instance) { ApTraps.OnDie(__instance); }

    static void ShopPick_Postfix(ShopAbilityScript __instance) { ApHooks.OnShopPickParts(__instance); }

    static void ShopStart_Postfix(ShopAbilityScript __instance) { ApHooks.OnShopStarted(__instance); }

    // New Part Drop Boost: replace the weighted rolls when the option is on
    static bool ChestPick_Prefix(LevelScript __instance, int x, int y, ref int __result)
    {
        int pick = ApHooks.PickChestReward(__instance, x, y);
        if (pick < 0) return true;
        __result = pick;
        return false;
    }

    static bool EnemyPick_Prefix(FamilyScript __instance, PartSpot partSpot, ref GameObject __result)
    {
        GameObject pick = ApHooks.PickEnemyPart(__instance, partSpot);
        if (pick == null) return true;
        __result = pick;
        return false;
    }

    // Buy(): creature.inventory.AddMe(part) -> ApHooks.ShopAddPart(inventory, part)
    //        creature.inventory.RoomForItem(name, false) -> ApHooks.ShopHasRoom(inventory, name, false)
    static IEnumerable<CodeInstruction> ShopBuy_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo hook = typeof(ApHooks).GetMethod("ShopAddPart");
        int n = 0, room = 0;
        foreach (CodeInstruction ci in instructions)
        {
            MethodInfo mi = ci.operand as MethodInfo;
            if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && mi != null && mi.Name == "AddMe"
                && mi.GetParameters().Length == 1 && mi.GetParameters()[0].ParameterType == typeof(BodyPartScript))
            {
                ci.opcode = OpCodes.Call;
                ci.operand = hook;
                n++;
            }
            else if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && mi != null && mi.Name == "RoomForItem")
            {
                ci.opcode = OpCodes.Call;
                ci.operand = typeof(ApHooks).GetMethod("ShopHasRoom");
                room++;
            }
            yield return ci;
        }
        if (n != 1 || room != 1) throw new Exception("expected one inventory.AddMe and one RoomForItem call in Buy, found " + n + " and " + room);
    }

    // Overclock: the player's hits do more damage while it lasts
    static void DmgAmount_Postfix(BaseHit __instance, ref float __result)
    {
        __result *= ApTraps.DamageFactor(__instance);
    }

    // Reverse Trap: human input only (AI brains do not read Controls)
    static void MoveAxis_Postfix(ref Vector2 __result)
    {
        if (ApTraps.Reversed) __result.x = -__result.x;
    }

    static bool StartLoadScene_Prefix(ref string level)
    {
        level = ApHooks.GateScene(level);
        return level != null;
    }

    static void LoadScene_Prefix(ref string sceneName) { sceneName = ApHooks.RemapScene(sceneName); }

    static void LoadNext_Prefix() { ApHooks.OnLoadNext(); }

    // "save" file name literal -> ApHooks.SavePath
    static IEnumerable<CodeInstruction> SavePath_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo getter = typeof(ApHooks).GetProperty("SavePath").GetGetMethod();
        foreach (CodeInstruction ci in instructions)
        {
            if (ci.opcode == OpCodes.Ldstr && (ci.operand as string) == "save")
            {
                ci.opcode = OpCodes.Call;
                ci.operand = getter;
            }
            yield return ci;
        }
    }

    // never touch Steam Cloud (protects the vanilla cloud save)
    static bool CloudExists_Prefix(ref bool __result) { __result = false; return false; }

    static bool Skip_Prefix() { return false; }

    static bool AddPart_Prefix(string partName) { return !ApHooks.OnPartAdded(partName); }

    static bool SaveColor_Prefix(int colorNum) { return !ApHooks.OnColorCollected(colorNum); }

    // capsule spawn check: SaveScript.LoadColorCollected -> ApHooks.ColorCapsuleTaken
    static IEnumerable<CodeInstruction> Capsule_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo vanilla = typeof(SaveScript).GetMethod("LoadColorCollected");
        MethodInfo hook = typeof(ApHooks).GetMethod("ColorCapsuleTaken");
        foreach (CodeInstruction ci in instructions)
        {
            if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && object.Equals(ci.operand, vanilla))
                ci.operand = hook;
            yield return ci;
        }
    }

    static void DestroyBlock_Prefix(LevelScript __instance, int x, int y) { ApHooks.OnBlockDestroyed(__instance, x, y); }

    static bool WorldPickup_Prefix(InventoryAbilityScript __instance, WorldBodyPartScript wbp) { return !ApHooks.OnWorldPartPickup(__instance, wbp); }

    static void LevelReward_Prefix(GameObject reward) { ApHooks.OnRewardPart(reward); }

    static bool GetAchievement_Prefix(ref bool __result)
    {
        if (!ApHooks.HideSteamAchievements()) return true;
        __result = false;
        return false;
    }

    static void SetAchievement_Prefix(AchievementHandler.Achievement achievement) { ApHooks.OnAchievement((int)achievement); }

    static void UserStat_Prefix(AchievementHandler.Steam_User_Stat userstat, int quantity) { ApHooks.OnUserStat((int)userstat, quantity); }
}
