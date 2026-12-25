// Bridge to the Megabyte Punch Client (apworld/client.py) over 127.0.0.1:Port: applies received items to the
// slot's save, reports checks and draws the status overlay.
//
// Protocol: UTF-8 lines, TAB-separated fields.
//  client -> game: SLOT <seed> <slot> <colorsanity> <achievements 0|1|2> <partsanity> <deathlink> <boost> <everydeath>
//                  STATE <level_access> <bit_bundles> <bits_per_bundle> <colors csv> <parts csv> <effects csv>
//                  CHECKED <location keys csv>
//                  MSG <text>
//                  DEATH <source> <cause>
//                  APDOWN
//  game -> client: HELLO <mod version>
//                  SLOTOK <seed>
//                  LOC <location key>
//                  PARTS <unique parts found>
//                  GOAL boss
//                  DEATH <cause>
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

public class ApMod : MonoBehaviour
{
    public const int Port = 47123;

    static ApMod instance;

    // slot / state (main thread only)
    public static bool SlotReady;       // SLOT received and slot save loaded
    public static bool ServerUp;        // the python client reports an AP connection
    public static bool ColorSanity;
    public static int AchievementSanity;
    public static bool PartSanity;
    public static bool DeathLink;
    public static bool DeathLinkEveryDeath;   // death_link_trigger: every life lost (else only a game over)
    public static bool NewPartBoost;   // parts whose check is not sent drop 10x as often
    static string[] trapItems = new string[0];
    static bool stateReceived;
    static string slotId;               // "<seed>_<slot>" sanitised
    static string slotName = "";
    static string slotSeed = "";        // seed exactly as the client sent it in SLOT (echoed back in SLOTOK)
    static int levelAccess;
    static bool goalDone;              // final boss defeated
    static int bitBundlesReceived, bitsPerBundle = 100;
    static string[] colorItems = new string[0];
    static string[] partItems = new string[0];
    static bool stateDirty;

    // persisted per slot
    static readonly Dictionary<string, bool> checkedLocs = new Dictionary<string, bool>();
    static readonly Dictionary<string, bool> foundParts = new Dictionary<string, bool>();
    static readonly Dictionary<string, bool> inventoryGiven = new Dictionary<string, bool>();   // received parts already put in the inventory once
    static float nextInventoryTry;
    static int bitBundlesApplied;
    // traps/boosts already set off in this slot, by their index in the received trap list (boosts can fire ahead
    // of traps that are still waiting, so a plain count is not enough)
    static readonly Dictionary<string, bool> effectsDone = new Dictionary<string, bool>();
    static Save appliedToSave;
    static int tournamentWins;
    static int[] stats = new int[4];   // Steam_User_Stat order: bit pickups, kills, bits spent, shields broken
    static bool statsDirty;
    static float nextStatsSave;

    // networking
    static readonly object qLock = new object();
    static readonly Queue<string> inbox = new Queue<string>();
    static readonly Queue<string> outbox = new Queue<string>();
    Thread netThread;
    volatile bool running = true;
    static volatile bool bridgeConnected;

    // overlay
    class Toast { public string text; public float until; public bool warn; }
    static readonly List<Toast> toasts = new List<Toast>();
    GUIStyle style;

    public static int LevelAccess
    {
        get { return goalDone ? 6 : Mathf.Clamp(levelAccess, 0, 6); }
    }

    public static int HubIndex
    {
        get { return goalDone ? 7 : Mathf.Clamp(levelAccess, 0, 6); }
    }

    public static void EnsureExists()
    {
        if (instance != null) return;
        GameObject go = new GameObject("ArchipelagoMod");
        UnityEngine.Object.DontDestroyOnLoad(go);
        instance = go.AddComponent<ApMod>();
        UnityEngine.Debug.Log("[AP] Megabyte Punch Archipelago mod " + ApHooks.ModVersion + " loaded");
    }

    void Start()
    {
        netThread = new Thread(NetLoop);
        netThread.IsBackground = true;
        netThread.Start();
    }

    void OnApplicationQuit()
    {
        running = false;
        SaveState();
    }

    // networking thread
    void NetLoop()
    {
        while (running)
        {
            TcpClient tcp = null;
            try
            {
                tcp = new TcpClient();
                tcp.Connect("127.0.0.1", Port);
                tcp.NoDelay = true;
                NetworkStream ns = tcp.GetStream();
                bridgeConnected = true;
                Enqueue(inbox, "BRIDGEUP");
                byte[] buf = new byte[8192];
                char[] cbuf = new char[8192 + 4];
                Decoder dec = new UTF8Encoding(false).GetDecoder();
                StringBuilder pending = new StringBuilder();
                while (running && tcp.Connected)
                {
                    string[] toSend = null;
                    lock (qLock)
                    {
                        if (outbox.Count > 0) { toSend = outbox.ToArray(); outbox.Clear(); }
                    }
                    if (toSend != null)
                    {
                        StringBuilder sb = new StringBuilder();
                        for (int i = 0; i < toSend.Length; i++) sb.Append(toSend[i]).Append('\n');
                        byte[] data = Encoding.UTF8.GetBytes(sb.ToString());
                        ns.Write(data, 0, data.Length);
                    }
                    if (ns.DataAvailable)
                    {
                        int n = ns.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        int nc = dec.GetChars(buf, 0, n, cbuf, 0);
                        pending.Append(cbuf, 0, nc);
                        string all = pending.ToString();
                        int nl;
                        while ((nl = all.IndexOf('\n')) >= 0)
                        {
                            string line = all.Substring(0, nl).TrimEnd('\r');
                            all = all.Substring(nl + 1);
                            if (line.Length > 0) Enqueue(inbox, line);
                        }
                        pending.Length = 0;
                        pending.Append(all);
                    }
                    else
                    {
                        if (tcp.Client.Poll(0, SelectMode.SelectRead) && tcp.Client.Available == 0) break;
                        Thread.Sleep(20);
                    }
                }
            }
            catch (Exception) { }
            finally
            {
                if (tcp != null) { try { tcp.Close(); } catch (Exception) { } }
                if (bridgeConnected) { bridgeConnected = false; Enqueue(inbox, "BRIDGEDOWN"); }
            }
            if (running) Thread.Sleep(2000);
        }
    }

    static void Enqueue(Queue<string> q, string s)
    {
        lock (qLock) { q.Enqueue(s); }
    }

    static void Send(params string[] fields)
    {
        if (!bridgeConnected) return;
        Enqueue(outbox, string.Join("\t", fields));
    }

    // main thread
    void Update()
    {
        string[] lines = null;
        lock (qLock)
        {
            if (inbox.Count > 0) { lines = inbox.ToArray(); inbox.Clear(); }
        }
        if (lines != null)
            for (int i = 0; i < lines.Length; i++)
            {
                try { Handle(lines[i]); }
                catch (Exception e) { UnityEngine.Debug.Log("[AP] error handling '" + lines[i] + "': " + e); }
            }

        // kills / bits change constantly: flush the stat counters at most every 5 seconds
        if (statsDirty && Time.realtimeSinceStartup > nextStatsSave)
        {
            statsDirty = false;
            nextStatsSave = Time.realtimeSinceStartup + 5f;
            SaveState();
        }

        if (SlotReady) ApTraps.Update();
        if (SlotReady && stateReceived && Time.realtimeSinceStartup >= nextInventoryTry)
        {
            nextInventoryTry = Time.realtimeSinceStartup + 0.5f;
            GiveReceivedPartToInventory();
        }

        if (SlotReady && GameHandler.Instance != null)
        {
            if (!object.ReferenceEquals(GameHandler.save, appliedToSave)) stateDirty = true;
            if (stateDirty) ApplyState();
        }
    }

    void Handle(string line)
    {
        string[] f = line.Split('\t');
        switch (f[0])
        {
            case "BRIDGEUP":
                Send("HELLO", ApHooks.ModVersion);
                break;
            case "BRIDGEDOWN":
                ServerUp = false;
                Notify("Lost connection to the Megabyte Punch Client.", true);
                break;
            case "APDOWN":
                ServerUp = false;
                break;
            case "SLOT":
                DeathLink = f.Length > 6 && f[6] == "1";
                DeathLinkEveryDeath = f.Length > 8 && f[8] == "1";
                NewPartBoost = f.Length > 7 && f[7] == "1";
                OnSlot(f[1], f[2], f.Length > 3 && f[3] == "1", f.Length > 4 ? ParseInt(f[4]) : 0, f.Length > 5 && f[5] == "1");
                break;
            case "STATE":
                levelAccess = int.Parse(f[1]);
                bitBundlesReceived = int.Parse(f[2]);
                bitsPerBundle = int.Parse(f[3]);
                colorItems = SplitCsv(f.Length > 4 ? f[4] : "");
                partItems = SplitCsv(f.Length > 5 ? f[5] : "");
                trapItems = SplitCsv(f.Length > 6 ? f[6] : "");
                QueueNewTraps();
                stateReceived = true;
                stateDirty = true;
                break;
            case "CHECKED":
                {
                    string[] keys = SplitCsv(f.Length > 1 ? f[1] : "");
                    bool changed = false;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        if (!checkedLocs.ContainsKey(keys[i])) { checkedLocs[keys[i]] = true; changed = true; }
                        // the server remembers tournament win checks even if the local state file was lost
                        int won;
                        if (keys[i].StartsWith("tourney:") && TryInt(keys[i].Substring(8), out won) && won > tournamentWins)
                        { tournamentWins = won; changed = true; }
                    }
                    if (keys.Length > 0 && Array.IndexOf(keys, "clear:Lvl6Fight1") >= 0) goalDone = true;
                    if (changed) SaveState();
                }
                break;
            case "MSG":
                if (f.Length > 1) Notify(f[1], false);
                break;
            case "DEATH":
                if (SlotReady && DeathLink) ApTraps.ReceiveDeath(f.Length > 1 ? f[1] : "", f.Length > 2 ? f[2] : "Someone died.");
                break;
        }
    }

    static string[] SplitCsv(string s)
    {
        if (string.IsNullOrEmpty(s)) return new string[0];
        return s.Split(',');
    }

    static int ParseInt(string s)
    {
        int v;
        return TryInt(s, out v) ? v : 0;
    }

    void OnSlot(string seed, string slot, bool colorSanity, int achievementSanity, bool partSanity)
    {
        string id = Sanitize(seed + "_" + slot);
        slotSeed = seed;
        ServerUp = true;
        ColorSanity = colorSanity;
        AchievementSanity = achievementSanity;
        PartSanity = partSanity;
        if (SlotReady && id == slotId)
        {
            ResendAll();
            return;
        }
        // switching slots in the middle of an adventure would corrupt it - go back to the title screen
        bool inAdventure = ApHooks.IsAdventureScene(Application.loadedLevelName ?? "");
        if (SlotReady) SaveState();

        slotId = id;
        slotName = slot;
        levelAccess = 0; bitBundlesReceived = 0;
        colorItems = new string[0]; partItems = new string[0]; trapItems = new string[0];
        ApTraps.Clear();
        stateReceived = false;
        LoadState();
        ApHooks.SetSavePath(ApHooks.SaveDir + "/" + slotId + ".xml");
        GameHandler gh = GameHandler.Instance;
        if (gh != null)
        {
            gh.DestroyAllPlayers();
            GameHandler.save = SaveScript.loadSaveFile();
            gh.SetGameProgress(GameHandler.save.gameProgress);
            gh.AddTotalBits(GameHandler.save.totalBits - gh.GetTotalBits());
            SaveScript.WriteSaveFile();
        }
        SlotReady = true;
        stateDirty = true;
        Notify("Connected as " + slot + ".", false);
        ResendAll();
        if (inAdventure && gh != null)
        {
            // a different slot was connected mid-adventure: return to the title screen through the game's own loader
            gh.levelEndDecided = false;
            gh.StartLoadScene("startScreen", GameState.MENU, 0f);
        }
    }

    void ResendAll()
    {
        Send("SLOTOK", slotSeed);   // the client ignores LOC/PARTS/GOAL until it sees this for the seed it sent
        foreach (KeyValuePair<string, bool> kv in checkedLocs) Send("LOC", kv.Key);
        Send("PARTS", foundParts.Count.ToString());
        if (goalDone) Send("GOAL", "boss");
    }

    // apply received items to the live save (idempotent except bits, which are counted)
    void ApplyState()
    {
        stateDirty = false;
        GameHandler gh = GameHandler.Instance;
        Save save = GameHandler.save;
        if (gh == null || save == null) return;

        if (!object.ReferenceEquals(save, appliedToSave))
        {
            // a brand new save ("New Game") starts with 0 bits, so every bundle must be re-applied
            if (appliedToSave != null && save.gameProgress == -2 && save.totalBits == 0) bitBundlesApplied = 0;
            appliedToSave = save;
            // GameHandler caches the bit total separately; "New Game" replaces the save without resetting it
            if (gh.GetTotalBits() != save.totalBits) gh.AddTotalBits(save.totalBits - gh.GetTotalBits());
        }

        bool dirty = false;

        // part sanity: the collection holds only the starting parts and parts received from Archipelago
        if (PartSanity && stateReceived && save.partCollection != null)
        {
            List<string> keep = new List<string>();
            for (int i = 0; i < save.partCollection.Length; i++)
                if (!BlockPart(save.partCollection[i])) keep.Add(save.partCollection[i]);
            if (keep.Count != save.partCollection.Length)
            {
                UnityEngine.Debug.Log("[AP] removed " + (save.partCollection.Length - keep.Count) + " part(s) not received from Archipelago");
                save.partCollection = keep.ToArray();
                dirty = true;
            }
        }

        // parts
        ApHooks.Granting = true;
        try
        {
            for (int i = 0; i < partItems.Length; i++)
            {
                string p = partItems[i];
                if (p.Length == 0 || SaveScript.HasPart(p)) continue;
                if (Resources.Load("Parts/BodyParts/" + p) == null) { UnityEngine.Debug.Log("[AP] unknown part " + p); continue; }
                SaveScript.AddPartToCollection(p);
                dirty = true;
            }
        }
        finally { ApHooks.Granting = false; }

        // colors (only when the capsules are shuffled - otherwise they behave like vanilla)
        if (ColorSanity && save.colors != null)
        {
            bool[] want = new bool[save.colors.Length];
            for (int i = 0; i < colorItems.Length; i++)
            {
                int c;
                if (TryInt(colorItems[i], out c) && c >= 0 && c < want.Length) want[c] = true;
            }
            for (int i = 0; i < want.Length; i++)
                if (want[i] && !save.colors[i]) { save.colors[i] = true; dirty = true; }
        }

        // bits
        if (bitBundlesReceived > bitBundlesApplied)
        {
            int add = (bitBundlesReceived - bitBundlesApplied) * bitsPerBundle;
            GiveBundleBits(gh, add);
            Notify("Received " + add + " bits for the shop.", false);
            bitBundlesApplied = bitBundlesReceived;
            SaveScript.WriteSaveFile();   // persist the bits before recording them as applied
            SaveState();
        }

        // level access: refresh the hub so newly unlocked doors appear
        if (save.gameProgress >= 0 && gh.GetGameProgress() != HubIndex)
        {
            string scene = Application.loadedLevelName ?? "";
            int hubNum;
            if (ApHooks.TryParseHub(scene, out hubNum))
            {
                Notify("Level access changed - reloading the hub.", false);
                gh.StartHub(HubIndex); // GateScene/RemapScene fix up gameProgress
            }
            else if (!scene.StartsWith("Lvl") && !scene.StartsWith("SubHub"))
            {
                gh.SetGameProgress(HubIndex);
            }
        }

        if (dirty) SaveScript.WriteSaveFile();
    }

    static bool TryInt(string s, out int v)
    {
        v = 0;
        try { v = int.Parse(s); return true; } catch (Exception) { return false; }
    }

    // checks
    public static void SendLocation(string key)
    {
        if (!SlotReady) return;
        if (!checkedLocs.ContainsKey(key))
        {
            checkedLocs[key] = true;
            SaveState();
        }
        Send("LOC", key);
    }

    public static void SendGoal()
    {
        if (!SlotReady) return;
        goalDone = true;
        SaveState();
        Send("GOAL", "boss");
        Notify("Final boss defeated! Sent to Archipelago.", false);
    }

    public static bool IsLocationChecked(string key)
    {
        return checkedLocs.ContainsKey(key);
    }

    // Every part received from Archipelago is also put in the fighter's inventory once (as if downloaded), so it can
    // be swapped in mid-stage. One part per call; waits while the player is not in control or the inventory is full.
    static void GiveReceivedPartToInventory()
    {
        string next = null;
        for (int i = 0; i < partItems.Length; i++)
            if (partItems[i].Length > 0 && !inventoryGiven.ContainsKey(partItems[i])) { next = partItems[i]; break; }
        if (next == null) return;
        GameObject p = ApTraps.PlayerInControl();
        CreatureScript c = p != null ? p.GetComponent<CreatureScript>() : null;
        if (c == null || c.inventory == null || !c.inventory.RoomForItem(next, false)) return;
        GameObject prefab = Resources.Load("Parts/BodyParts/" + next) as GameObject;
        if (prefab == null) { inventoryGiven[next] = true; SaveState(); return; }
        GameObject go = (GameObject)UnityEngine.Object.Instantiate(prefab, p.transform.position, Quaternion.identity);
        go.name = next;
        BodyPartScript bp = go.GetComponent<BodyPartScript>();
        if (bp == null) { UnityEngine.Object.Destroy(go); inventoryGiven[next] = true; SaveState(); return; }
        ApHooks.Granting = true;
        try { c.inventory.AddMe(bp); }
        finally { ApHooks.Granting = false; }
        if (GameHandler.Instance != null) GameHandler.Instance.PlayClip(Clip.PICKUP);
        inventoryGiven[next] = true;
        SaveState();
        Notify(PartLabel(next) + " added to your inventory.", false);
    }

    // Bit Bundles: hand them over like a bit pickup when a fighter is on screen, so the bit counter and "+N" pop-up
    // show them (the HUD counts bits picked up since entering the scene; the shop spends the banked total, which
    // GiveBits also adds to). No extra life for crossing 64 bits, and no Steam bit-collection stat.
    static void GiveBundleBits(GameHandler gh, int add)
    {
        GameObject p = gh.GetAnyInGameHumanPlayer();
        DynamicObject d = p != null ? p.GetComponent<DynamicObject>() : null;
        if (d == null || d.GetIsDead())
        {
            gh.AddTotalBits(add);
            return;
        }
        d.lifeRecievedAtBits += add;
        ApHooks.Granting = true;
        try { d.GiveBits(add); }
        catch (Exception e)
        {
            UnityEngine.Debug.Log("[AP] GiveBits failed, banking instead: " + e);
            gh.AddTotalBits(add);
        }
        finally { ApHooks.Granting = false; }
        ApHooks.RefreshShopBits();
    }

    // the name the game's collection screen shows for a part prefab
    public static string PartLabel(string prefab)
    {
        try
        {
            GameObject g = Resources.Load("Parts/BodyParts/" + prefab) as GameObject;
            BodyPartScript bp = g != null ? g.GetComponent<BodyPartScript>() : null;
            DescriptionDataScript desc = GameHandler.Instance != null ? GameHandler.Instance.partDescriptionData : null;
            if (bp != null && desc != null && desc.names != null && bp.index >= 0 && bp.index < desc.names.Length
                && !string.IsNullOrEmpty(desc.names[bp.index]))
                return desc.names[bp.index];
        }
        catch (Exception) { }
        return prefab;
    }

    // a part found in the game is a check, not an item: keep it out of the collection unless Archipelago sent it
    public static bool BlockPart(string part)
    {
        if (!SlotReady || !PartSanity || !stateReceived || part == null) return false;
        string clean = part.Replace("(Clone)", string.Empty).Trim();
        if (clean.Length == 0 || clean.StartsWith("default")) return false;
        return Array.IndexOf(partItems, clean) < 0;
    }

    // every whole tournament (all 8 rounds) won in this slot: "Tournament Win N". The client counts them for the
    // tournament goal.
    public static void TournamentFightWon(bool finalRound)
    {
        if (!SlotReady || !finalRound) return;
        tournamentWins++;
        SaveState();
        SendLocation("tourney:" + tournamentWins);
    }

    // traps: queue every received trap that has not gone off yet in this slot
    static void QueueNewTraps()
    {
        for (int i = 0; i < trapItems.Length; i++)
            if (!effectsDone.ContainsKey(i.ToString())) ApTraps.Enqueue(i, trapItems[i]);
    }

    public static void TrapFired(int index)
    {
        effectsDone[index.ToString()] = true;
        SaveState();
    }

    public static void SendDeath()
    {
        Send("DEATH", slotName + " was scrapped in " + (Application.loadedLevelName ?? "the adventure") + ".");
    }

    public static void PartDiscovered(string part)
    {
        if (!SlotReady || part.Length == 0 || part.StartsWith("default")) return;
        SendLocation("part:" + part);
        if (foundParts.ContainsKey(part)) return;
        foundParts[part] = true;
        SaveState();
        Send("PARTS", foundParts.Count.ToString());
    }

    // Steam-side stat achievements, counted per slot. Thresholds match the location names in the apworld.
    static readonly string[][] statAch = {
        new string[] { "1024:Ach_Kilobyte" },
        new string[] { "100:Ach_Destroy_100_enemies", "500:Ach_Destroy_500_enemies", "1000:Ach_Destroy_1000_enemies" },
        new string[] { "2000:Ach_BigSpender" },
        new string[] { "20:Ach_Shield_Breaker" },
    };

    public static void AddStat(int stat, int quantity)
    {
        if (!SlotReady || stat < 0 || stat >= stats.Length || quantity <= 0) return;
        stats[stat] += quantity;
        foreach (string t in statAch[stat])
        {
            int colon = t.IndexOf(':');
            if (stats[stat] >= int.Parse(t.Substring(0, colon))) SendLocation("ach:" + t.Substring(colon + 1));
        }
        statsDirty = true;
    }

    // persistence
    static string StatePath { get { return ApHooks.SaveDir + "/" + slotId + ".state"; } }

    static void LoadState()
    {
        checkedLocs.Clear();
        foundParts.Clear();
        inventoryGiven.Clear();
        bitBundlesApplied = 0;
        goalDone = false;
        appliedToSave = null;
        stats = new int[4];
        tournamentWins = 0;
        effectsDone.Clear();
        string[] lines = ApStateFile.Read(StatePath);
        if (lines == null) return;
        for (int i = 0; i < lines.Length; i++)
        {
            int eq = lines[i].IndexOf('=');
            if (eq < 0) continue;
            string k = lines[i].Substring(0, eq), v = lines[i].Substring(eq + 1);
            if (k == "bits") TryInt(v, out bitBundlesApplied);
            else if (k == "goal") goalDone = v == "1";
            else if (k == "checked") { string[] a = SplitCsv(v); for (int j = 0; j < a.Length; j++) checkedLocs[a[j]] = true; }
            else if (k == "found") { string[] a = SplitCsv(v); for (int j = 0; j < a.Length; j++) foundParts[a[j]] = true; }
            else if (k == "inv") { string[] a = SplitCsv(v); for (int j = 0; j < a.Length; j++) inventoryGiven[a[j]] = true; }
            else if (k == "tourney") TryInt(v, out tournamentWins);
            else if (k == "effects") { string[] a = SplitCsv(v); for (int j = 0; j < a.Length; j++) effectsDone[a[j]] = true; }
            else if (k == "traps")
            {
                // saves from before per-index tracking: the first n effects had fired
                int n; TryInt(v, out n);
                for (int j = 0; j < n; j++) effectsDone[j.ToString()] = true;
            }
            else if (k == "stats") { string[] a = SplitCsv(v); for (int j = 0; j < a.Length && j < stats.Length; j++) TryInt(a[j], out stats[j]); }
        }
    }

    static void SaveState()
    {
        if (slotId == null) return;
        try
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("slot=").Append(slotName).Append('\n');
            sb.Append("bits=").Append(bitBundlesApplied).Append('\n');
            sb.Append("goal=").Append(goalDone ? "1" : "0").Append('\n');
            sb.Append("checked=").Append(JoinKeys(checkedLocs)).Append('\n');
            sb.Append("found=").Append(JoinKeys(foundParts)).Append('\n');
            sb.Append("inv=").Append(JoinKeys(inventoryGiven)).Append('\n');
            sb.Append("tourney=").Append(tournamentWins).Append('\n');
            sb.Append("effects=").Append(JoinKeys(effectsDone)).Append('\n');
            sb.Append("stats=").Append(stats[0]).Append(',').Append(stats[1]).Append(',').Append(stats[2]).Append(',').Append(stats[3]).Append('\n');
            ApStateFile.Write(StatePath, sb.ToString());
        }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] SaveState: " + e); }
    }

    static string JoinKeys(Dictionary<string, bool> d)
    {
        string[] a = new string[d.Count];
        d.Keys.CopyTo(a, 0);
        return string.Join(",", a);
    }

    static string Sanitize(string s)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
        }
        return sb.ToString();
    }

    // overlay
    public static void Notify(string text, bool warn)
    {
        UnityEngine.Debug.Log("[AP] " + text);
        lock (toasts)
        {
            if (toasts.Count > 0 && toasts[toasts.Count - 1].text == text)
            {
                toasts[toasts.Count - 1].until = Time.realtimeSinceStartup + 6f;
                return;
            }
            Toast t = new Toast();
            t.text = text;
            t.warn = warn;
            t.until = Time.realtimeSinceStartup + (warn ? 8f : 6f);
            toasts.Add(t);
            while (toasts.Count > 5) toasts.RemoveAt(0);
        }
    }

    Texture2D bg;
    string lastStatus;
    float statusUntil;
    GUIStyle toastStyle, toastMeasure;
    int styledForHeight;

    void BuildStyles()
    {
        styledForHeight = Screen.height;
        if (bg == null)
        {
            bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.62f));
            bg.Apply();
        }
        style = new GUIStyle(GUI.skin.label);
        style.fontSize = Mathf.Clamp(Screen.height / 52, 11, 22);
        style.fontStyle = FontStyle.Bold;
        style.wordWrap = false;
        style.padding = new RectOffset(8, 8, 4, 4);
        style.margin = new RectOffset(0, 0, 0, 0);
        toastStyle = new GUIStyle(style);
        toastStyle.fontSize = Mathf.Clamp(Screen.height / 60, 10, 19);
        toastStyle.fontStyle = FontStyle.Normal;
        toastStyle.wordWrap = true;
        toastMeasure = new GUIStyle(toastStyle);
        toastMeasure.wordWrap = false;   // CalcSize on a word-wrapping style returns a near-zero width in Unity 4
    }

    void OnGUI()
    {
        if (style == null || styledForHeight != Screen.height) BuildStyles();
        GUI.depth = -1000;

        // status pill, top-right (the game prints its version label in the top-left corner)
        string status;
        Color col;
        if (!bridgeConnected) { status = "Archipelago: Open the Megabyte Punch Client"; col = new Color(1f, 0.6f, 0.45f); }
        else if (!SlotReady) { status = "Archipelago: Connect the client to a server"; col = new Color(1f, 0.85f, 0.45f); }
        else
        {
            status = "AP  " + slotName + (ServerUp ? "" : "  (server offline)");
            col = ServerUp ? new Color(0.6f, 1f, 0.6f) : new Color(1f, 0.85f, 0.45f);
        }
        // Only on screen briefly after it changes, while F1 is held, or persistently when something is wrong
        // on the title screen (where it explains why Adventure is blocked).
        float now = Time.realtimeSinceStartup;
        if (status != lastStatus) { lastStatus = status; statusUntil = now + 5f; }
        bool problem = !bridgeConnected || !SlotReady || !ServerUp;
        bool onTitle = !ApHooks.IsAdventureScene(Application.loadedLevelName ?? "");
        float alpha = (problem && onTitle) || Input.GetKey(KeyCode.F1) ? 1f : Mathf.Clamp01(statusUntil - now);
        Color old = GUI.color;
        if (alpha > 0f)
        {
            GUIContent sc = new GUIContent(status);
            Vector2 ss = style.CalcSize(sc);
            Rect sr = new Rect(Screen.width - ss.x - 8, 8, ss.x, ss.y);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(sr, bg);
            style.normal.textColor = col;
            GUI.Label(sr, sc, style);
        }

        // toasts, bottom-left, newest at the bottom
        float maxW = Mathf.Min(Screen.width * 0.45f, toastStyle.fontSize * 40f);
        float y = Screen.height - 12;
        lock (toasts)
        {
            toasts.RemoveAll(delegate(Toast t) { return t.until < now; });
            for (int i = toasts.Count - 1; i >= 0 && y > Screen.height * 0.4f; i--)
            {
                GUIContent c = new GUIContent(toasts[i].text);
                float w = Mathf.Min(maxW, toastMeasure.CalcSize(c).x);
                float h = toastStyle.CalcHeight(c, w);
                y -= h;
                Rect r = new Rect(8, y, w, h);
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(toasts[i].until - now));
                GUI.DrawTexture(r, bg);
                toastStyle.normal.textColor = toasts[i].warn ? new Color(1f, 0.65f, 0.45f) : Color.white;
                GUI.Label(r, c, toastStyle);
                y -= 4;
            }
        }
        GUI.color = old;
    }
}
