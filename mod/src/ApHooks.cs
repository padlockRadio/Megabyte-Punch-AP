// Hook logic, called from the Harmony patches in Plugin.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

public static class ApHooks
{
    public const string ModVersion = "0.9.1";
    public const string SaveDir = "ap_saves";
    const string OfflineSave = "ap_saves/_not_connected.xml";

    static string savePath = OfflineSave;

    /// <summary>True while ApMod is granting an item, so the part hook does not count it as a discovery.</summary>
    public static bool Granting;

    static ApHooks()
    {
        try { if (!Directory.Exists(SaveDir)) Directory.CreateDirectory(SaveDir); }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] could not create save dir: " + e); }
    }

    // patched into SaveScript.loadSaveFile / WriteSaveFile in place of the "save" literal
    public static string SavePath
    {
        get { return savePath; }
    }

    internal static void SetSavePath(string p) { savePath = p; }

    // patched at the top of GameHandler.Awake
    public static void Boot()
    {
        ApMod.EnsureExists();
    }

    // patched at the top of GameHandler.StartLoadScene(string, GameState, float).
    // Returning null cancels the load.
    public static string GateScene(string scene)
    {
        if (scene == null) return null;
        if (IsAdventureScene(scene) && !ApMod.SlotReady)
        {
            ApMod.Notify("Connect the Megabyte Punch Client to Archipelago before starting Adventure.", true);
            return null;
        }
        int lvl = LevelOf(scene);
        if (lvl > ApMod.LevelAccess && LevelOf(Application.loadedLevelName ?? "") != lvl)
        {
            // hub doors can lead past the player's Progressive Level Access - refuse and undo StartLevel's bookkeeping
            GameHandler gh = GameHandler.Instance;
            if (gh != null) { gh.atLevel = 0; gh.levelProgress = GameHandler.LevelProgressState.HUB; }
            ApMod.Notify("This level is locked. Find more Progressive Level Access first (" + ApMod.LevelAccess + "/6).", true);
            return null;
        }
        return RemapScene(scene);
    }

    // patched at the top of GameHandler.LoadScene(string) (covers coroutine-only loads such as the intro)
    public static string RemapScene(string scene)
    {
        if (scene == null || !ApMod.SlotReady) return scene;
        int hubNum;
        if (TryParseHub(scene, out hubNum))
        {
            int target = ApMod.HubIndex;
            GameHandler gh = GameHandler.Instance;
            if (gh != null && gh.GetGameProgress() != target)
            {
                gh.SetGameProgress(target);
            }
            if (hubNum != target)
            {
                UnityEngine.Debug.Log("[AP] hub remap " + scene + " -> Hub" + target);
                // the boss door state belonged to the vanilla "next" level - reset it
                SaveScript.SaveBossEncountered(false);
            }
            return "Hub" + target;
        }
        return scene;
    }

    // patched at the top of GameHandler.LoadNext()
    public static void OnLoadNext()
    {
        try
        {
            GameHandler gh = GameHandler.Instance;
            if (gh == null || gh.levelEndDecided) return;
            string cur = Application.loadedLevelName;
            if (cur == null || !cur.StartsWith("Lvl")) return;
            ApMod.SendLocation("clear:" + cur);
            if (cur == "Lvl6Fight1") ApMod.SendGoal();
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnLoadNext: " + e); }
    }

    // patched at the top of SaveScript.AddPartToCollection(string); returning true skips the vanilla add.
    // Only a part new to the collection counts as found; one Archipelago has not sent stays out of the collection.
    public static bool OnPartAdded(string partName)
    {
        if (Granting || partName == null) return false;
        try
        {
            string clean = partName.Replace("(Clone)", string.Empty).Trim();
            if (SaveScript.HasPart(partName) || SaveScript.HasPart(clean)) return false;
            ApMod.PartDiscovered(clean);
            return ApMod.BlockPart(clean);
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnPartAdded: " + e); return false; }
    }

    // patched at the top of InventoryAbilityScript.AddMe(WorldBodyPartScript): a player grabbed a part in the world
    // (the vanilla collection save only happens at the next scene change). A part Archipelago has not sent is
    // destroyed instead of going into the inventory; returning true skips the vanilla pickup.
    public static bool OnWorldPartPickup(InventoryAbilityScript inv, WorldBodyPartScript wbp)
    {
        try
        {
            if (Granting || inv == null || wbp == null || wbp.bpScript == null) return false;
            CreatureScript c = inv.creature;
            if (c == null || c.dynamic == null || !c.dynamic.human) return false;
            string name = wbp.bpScript.gameObject.name.Replace("(Clone)", string.Empty).Trim();
            ApMod.PartDiscovered(name);
            if (!ApMod.BlockPart(name)) return false;
            if (GameHandler.Instance != null) GameHandler.Instance.PlayClip(Clip.PICKUP, true);
            GameObject partObj = wbp.bpScript.gameObject;
            if (wbp.gameObject != partObj) UnityEngine.Object.Destroy(wbp.gameObject);
            UnityEngine.Object.Destroy(partObj);
            return true;
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnWorldPartPickup: " + e); return false; }
    }

    // postfix of ShopAbilityScript.PickParts: stock the cheapest parts whose check is not sent yet, from the pool
    // unlocked by Level Access (2 more per access, all of it at 6). Start instantiates every spot, so empty spots get
    // a stand-in here that OnShopStarted removes, leaving them "Sold out."
    static FieldInfo shopItemsField, shopPartsField;
    static int shopEmptyFrom = -1;   // first spot of the shop being set up that has nothing to sell
    public static void OnShopPickParts(ShopAbilityScript shop)
    {
        shopEmptyFrom = -1;
        try
        {
            if (!ApMod.SlotReady || !ApMod.PartSanity || shop == null || shop.shopItemPool == null || shop.shopItemSpots == null) return;
            if (shopItemsField == null)
                shopItemsField = typeof(ShopAbilityScript).GetField("shopItems", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            int spots = shop.shopItemSpots.Length;
            int access = ApMod.LevelAccess;
            int max = access >= 6 ? shop.shopItemPool.Length : Math.Min(shop.shopItemPool.Length, 2 * access + spots);
            List<ShopAbilityScript.ShopItem> fresh = new List<ShopAbilityScript.ShopItem>();   // check not sent
            Dictionary<string, bool> seen = new Dictionary<string, bool>();
            ShopAbilityScript.ShopItem standIn = null;
            for (int k = 0; k < max; k++)
            {
                ShopAbilityScript.ShopItem it = shop.shopItemPool[k];
                if (it == null || it.itemPrefab == null || seen.ContainsKey(it.itemPrefab.name)) continue;
                seen[it.itemPrefab.name] = true;
                if (standIn == null) standIn = it;
                if (!ApMod.IsLocationChecked("part:" + it.itemPrefab.name)) fresh.Add(it);
            }
            if (standIn == null) return;
            fresh.Sort(delegate(ShopAbilityScript.ShopItem a, ShopAbilityScript.ShopItem b) { return a.price.CompareTo(b.price); });
            ShopAbilityScript.ShopItem[] items = new ShopAbilityScript.ShopItem[spots];
            for (int i = 0; i < spots; i++)
            {
                ShopAbilityScript.ShopItem src = i < fresh.Count ? fresh[i] : standIn;
                items[i] = new ShopAbilityScript.ShopItem();
                items[i].itemPrefab = src.itemPrefab;
                items[i].price = src.price;
            }
            shopItemsField.SetValue(shop, items);
            if (fresh.Count < spots) shopEmptyFrom = fresh.Count;
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnShopPickParts: " + e); }
    }

    // postfix of ShopAbilityScript.Start: removes the stand-in parts of the spots with nothing to sell, so the
    // shopkeeper shows them as sold out (the game's own state for a bought spot)
    public static void OnShopStarted(ShopAbilityScript shop)
    {
        int from = shopEmptyFrom;
        shopEmptyFrom = -1;
        if (from < 0 || shop == null) return;
        try
        {
            if (shopPartsField == null)
                shopPartsField = typeof(ShopAbilityScript).GetField("parts", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            BodyPartScript[] parts = (BodyPartScript[])shopPartsField.GetValue(shop);
            if (parts == null) return;
            for (int i = from; i < parts.Length; i++)
            {
                if (parts[i] != null) UnityEngine.Object.Destroy(parts[i].gameObject);
                parts[i] = null;
            }
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnShopStarted: " + e); }
    }

    // replaces inventory.RoomForItem(name, false) in ShopAbilityScript.Buy: a part Archipelago has not sent never
    // enters the inventory, so a full one must not stop the player from buying its check
    public static bool ShopHasRoom(InventoryAbilityScript inv, string partName, bool putBackExemption)
    {
        return ApMod.BlockPart(partName) || inv.RoomForItem(partName, putBackExemption);
    }

    // the shop writes its "Total bits" sign once when it opens: rewrite it when Archipelago hands over bits
    static FieldInfo totalBitsSignField;
    public static void RefreshShopBits()
    {
        try
        {
            ShopAbilityScript shop = (ShopAbilityScript)UnityEngine.Object.FindObjectOfType(typeof(ShopAbilityScript));
            if (shop == null) return;
            if (totalBitsSignField == null)
                totalBitsSignField = typeof(ShopAbilityScript).GetField("totalBitsSign", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            GameObject sign = (GameObject)totalBitsSignField.GetValue(shop);
            if (sign == null) return;
            TextMesh text = sign.transform.GetChild(0).GetComponent<TextMesh>();
            text.text = "Total bits: \n " + GameHandler.Instance.GetTotalBits();
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] RefreshShopBits: " + e); }
    }

    // replaces inventory.AddMe(part) in ShopAbilityScript.Buy: buying a part Archipelago has not sent only sends
    // its check (the bits are still spent)
    public static void ShopAddPart(InventoryAbilityScript inv, BodyPartScript bp)
    {
        string name = bp != null ? bp.name.Replace("(Clone)", string.Empty).Trim() : "";
        bool block = false;
        try
        {
            if (bp != null && inv != null && inv.creature != null && inv.creature.dynamic != null && inv.creature.dynamic.human)
            {
                ApMod.PartDiscovered(name);
                block = ApMod.BlockPart(name);
            }
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] ShopAddPart: " + e); }
        SetThanksLine(block);
        if (!block) { inv.AddMe(bp); return; }
        UnityEngine.Object.Destroy(bp.gameObject);
    }

    // the shopkeeper's "I've put the chosen part in your inventory." is wrong for a part that only sends its check.
    // Set at every sale, before the dialog opens.
    const string SentLine = "I've sent the chosen part \nto Archipelago.\n";
    static string inventoryLine;
    static void SetThanksLine(bool sent)
    {
        try
        {
            ShopAbilityScript shop = (ShopAbilityScript)UnityEngine.Object.FindObjectOfType(typeof(ShopAbilityScript));
            if (shop == null) return;
            string[] lines = GameHandler.Instance.dialogData.dialogs[shop.thanksOutroDialog].lines;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] == null) continue;
                if (sent && lines[i].Contains("inventory")) { inventoryLine = lines[i]; lines[i] = SentLine; }
                else if (!sent && lines[i] == SentLine) lines[i] = inventoryLine;
            }
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] SetThanksLine: " + e); }
    }

    // true from the shopkeeper's greeting until the shop closes
    static FieldInfo shopStateField;
    public static bool IsShopping()
    {
        ShopAbilityScript shop = (ShopAbilityScript)UnityEngine.Object.FindObjectOfType(typeof(ShopAbilityScript));
        if (shop == null) return false;
        if (shopStateField == null)
            shopStateField = typeof(ShopAbilityScript).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        return Convert.ToInt32(shopStateField.GetValue(shop)) != 0;   // 0 = STANDBY
    }

    // New Part Drop Boost: parts whose check is not sent yet get 10x their weight. Both rolls below mirror the
    // game's own weighted pick.
    public const float PartBoost = 10f;

    static bool Boosting { get { return ApMod.SlotReady && ApMod.NewPartBoost; } }

    static float Boost(GameObject part)
    {
        if (part == null || part.GetComponent<BodyPartScript>() == null) return 1f;
        string name = part.name.Replace("(Clone)", string.Empty).Trim();
        return ApMod.IsLocationChecked("part:" + name) ? 1f : PartBoost;
    }

    // replaces LevelScript.PickObjToDrop(x, y): which reward a breaking block (chest) drops. -1 = use vanilla.
    public static int PickChestReward(LevelScript ls, int x, int y)
    {
        if (!Boosting || ls == null) return -1;
        try
        {
            BlockDataScript block = BlockAt(ls, x, y);
            if (block == null) return -1;
            BlockDataScript.Reward[] rewards = block.rewards;
            if (rewards == null || rewards.Length == 0) return -1;
            float total = 0f;
            float[] w = new float[rewards.Length];
            for (int i = 0; i < rewards.Length; i++)
            {
                w[i] = rewards[i].occurence * Boost(rewards[i].obj);
                total += w[i];
            }
            float roll = UnityEngine.Random.Range(0f, total), acc = 0f;
            for (int i = 0; i < rewards.Length; i++)
            {
                acc += w[i];
                if (acc >= roll) return i;
            }
            return rewards.Length - 1;
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] PickChestReward: " + e); return -1; }
    }

    // replaces FamilyScript.PickBodyPart(spot): the part a random enemy wears in one slot. null = use vanilla.
    static FieldInfo setMatField;
    public static GameObject PickEnemyPart(FamilyScript fam, PartSpot spot)
    {
        if (!Boosting || fam == null || fam.partPool == null || spot == null) return null;
        try
        {
            List<int> cands = new List<int>();
            List<float> w = new List<float>();
            float total = 0f;
            for (int i = 0; i < fam.partPool.Length; i++)
            {
                FamilyScript.PartPoolEntry e = fam.partPool[i];
                if (e == null || e.part == null || (e.isUsed && e.onePerCreature)) continue;
                BodyPartScript bp = e.part.GetComponent<BodyPartScript>();
                if (bp == null || !bp.FitsOn(spot.type)) continue;
                float weight = e.occurence * Boost(e.part);
                cands.Add(i);
                w.Add(weight);
                total += weight;
            }
            if (cands.Count == 0 || total <= 0f) return null;
            float roll = UnityEngine.Random.Range(0f, total), acc = 0f;
            int pick = cands[cands.Count - 1];
            for (int k = 0; k < cands.Count; k++)
            {
                acc += w[k];
                if (acc >= roll) { pick = cands[k]; break; }
            }
            FamilyScript.PartPoolEntry chosen = fam.partPool[pick];
            if (chosen.palette != null)
            {
                if (setMatField == null)
                    setMatField = typeof(FamilyScript).GetField("setMat", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (setMatField != null) setMatField.SetValue(fam, chosen.palette);
            }
            chosen.isUsed = true;
            return chosen.part;
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] PickEnemyPart: " + e); return null; }
    }

    static FieldInfo gridField, blockDataField;

    // the block type at cell (x, y); LevelScript keeps its grid and block table private
    static BlockDataScript BlockAt(LevelScript ls, int x, int y)
    {
        if (gridField == null)
        {
            gridField = typeof(LevelScript).GetField("grid", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            blockDataField = typeof(LevelScript).GetField("blockData", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }
        int idx = ((int[,])gridField.GetValue(ls))[y, x];
        BlockDataScript[] bd = (BlockDataScript[])blockDataField.GetValue(ls);
        return idx >= 0 && idx < bd.Length ? bd[idx] : null;
    }

    // patched at the top of LevelScript.DestroyBlock(int, int): a chest block is being broken
    public static void OnBlockDestroyed(LevelScript ls, int x, int y)
    {
        if (!ApMod.SlotReady || ls == null) return;
        try
        {
            BlockDataScript block = BlockAt(ls, x, y);
            if (block == null) return;
            string n = block.name;
            if (n == "PartChestData" || n == "MBChestData" || n == "BitChestData" || n == "Lvl1ChestData" || n == "Lvl2ChestData")
                ApMod.SendLocation("chest:" + Application.loadedLevelName + ":" + x + ":" + y);
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnBlockDestroyed: " + e); }
    }

    // patched at the top of GameHandler.CompleteTournamentRound(bool)
    public static void OnTournamentRound(bool humanWon)
    {
        try
        {
            if (!humanWon) return;
            // the prefix runs before the round is counted: this win completes the tournament when it was the last round
            GameHandler gh = GameHandler.Instance;
            TournamentHandlerScript th = TournamentHandlerScript.Instance;
            bool finalRound = gh != null && th != null && gh.tournamentProgress + 1 >= th.rounds;
            ApMod.TournamentFightWon(finalRound);
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnTournamentRound: " + e); }
    }

    // replaces SaveScript.HasPart in WinCeremonyScript.CreateTournamentComplete. The ceremony awards the first
    // prize this returns false for; with the collection limited to received parts, vanilla would hand out the same
    // prize every time, so a prize whose check was already sent counts as taken.
    public static bool TournamentPrizeTaken(string partName)
    {
        if (SaveScript.HasPart(partName)) return true;
        try
        {
            return ApMod.SlotReady && ApMod.IsLocationChecked("part:" + partName.Replace("(Clone)", string.Empty).Trim());
        }
        catch (Exception) { return false; }
    }

    // patched at the top of LevelCompleteGUIScript.InitLevelComplete: boss / tournament prize part.
    // Counts even if the part was already received from Archipelago.
    public static void OnRewardPart(GameObject reward)
    {
        if (Granting || reward == null) return;
        try { ApMod.PartDiscovered(reward.name.Replace("(Clone)", string.Empty).Trim()); }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnRewardPart: " + e); }
    }

    // patched at the top of AchievementHandler.GetAchievement: with achievement sanity on, pretend nothing is
    // unlocked on Steam so the game re-evaluates (and calls SetAchievement / UpdateUserStat for) everything.
    public static bool HideSteamAchievements()
    {
        return ApMod.SlotReady && ApMod.AchievementSanity > 0;
    }

    // patched at the top of AchievementHandler.SetAchievement(Achievement)
    public static void OnAchievement(int achievement)
    {
        try
        {
            string n = Enum.GetName(typeof(AchievementHandler.Achievement), achievement);
            if (n != null) ApMod.SendLocation("ach:" + n);
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnAchievement: " + e); }
    }

    // patched at the top of AchievementHandler.UpdateUserStat(Steam_User_Stat, int): Steam-side progress
    // achievements are re-counted per slot by the mod
    public static void OnUserStat(int stat, int quantity)
    {
        if (Granting) return;   // bits handed out by Archipelago are not "collected"
        try { ApMod.AddStat(stat, quantity); }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] OnUserStat: " + e); }
    }

    // patched at the top of SaveScript.SaveColorCollected(int). Return true to skip the vanilla body.
    public static bool OnColorCollected(int colorNum)
    {
        if (!ApMod.SlotReady || !ApMod.ColorSanity) return false;
        ApMod.SendLocation("color:" + colorNum);
        return true;
    }

    // replaces SaveScript.LoadColorCollected inside LevelScript (decides whether a capsule spawns)
    public static bool ColorCapsuleTaken(int colorNum)
    {
        if (!ApMod.SlotReady || !ApMod.ColorSanity) return SaveScript.LoadColorCollected(colorNum);
        return ApMod.IsLocationChecked("color:" + colorNum);
    }

    public static bool IsAdventureScene(string scene)
    {
        return scene.StartsWith("Hub") || scene.StartsWith("SubHub") || scene.StartsWith("Lvl");
    }

    /// <summary>Level index of a "Lvl{n}..." scene, else -1.</summary>
    public static int LevelOf(string scene)
    {
        if (scene == null || scene.Length < 4 || !scene.StartsWith("Lvl") || scene[3] < '0' || scene[3] > '9') return -1;
        return scene[3] - '0';
    }

    public static bool TryParseHub(string scene, out int num)
    {
        num = -1;
        if (scene == null || scene.Length < 4 || !scene.StartsWith("Hub")) return false;
        string rest = scene.Substring(3);
        for (int i = 0; i < rest.Length; i++) if (rest[i] < '0' || rest[i] > '9') return false;
        num = int.Parse(rest);
        return true;
    }
}
