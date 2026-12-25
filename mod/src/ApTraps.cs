// Traps, boosts and DeathLink. Effects fire one at a time, in receive order, while the player controls a fighter in
// the adventure (boosts also in a tournament match); until then they wait.
using System;
using System.Collections.Generic;
using UnityEngine;

public static class ApTraps
{
    const float Gap = 4f;   // seconds between two traps

    static readonly List<KeyValuePair<int, string>> pending = new List<KeyValuePair<int, string>>();
    static float nextFire;

    // timed effects (Time.realtimeSinceStartup)
    static float reverseUntil, gravityUntil;
    static readonly List<KeyValuePair<BasicMotionScript, float>> heavy = new List<KeyValuePair<BasicMotionScript, float>>();

    // Overclock: hits from a human player do OverclockFactor x damage for OverclockTime seconds (Harmony postfix on
    // BaseHit.DmgAmount, normal and special hits). Not tied to one fighter object, so it carries across tournament fights.
    const float OverclockFactor = 1.5f, OverclockTime = 30f;
    static float overclockUntil;
    static bool overclockOn;

    public static float DamageFactor(BaseHit hit)
    {
        if (!overclockOn || hit == null || hit.fromAbility == null) return 1f;
        DynamicObject d = hit.fromAbility.dynamicObject;
        return d != null && d.human ? OverclockFactor : 1f;
    }

    // DeathLink
    public static bool ReceivingDeath;
    static float ignoreOwnDeathUntil;

    // effects that help: they may also fire during a tournament match (traps only ever fire in the adventure)
    static bool IsBoost(string key) { return key == "overclock"; }

    // index = position in the slot's received trap/boost list (ApMod remembers which indices fired)
    public static bool IsQueued(int index)
    {
        for (int i = 0; i < pending.Count; i++) if (pending[i].Key == index) return true;
        return false;
    }

    public static void Enqueue(int index, string key)
    {
        if (!string.IsNullOrEmpty(key) && !IsQueued(index)) pending.Add(new KeyValuePair<int, string>(index, key));
    }

    public static void Clear()
    {
        pending.Clear();
        EndAll();
    }

    // state of play
    public static GameObject PlayerInControl()
    {
        return PlayerInControl(GameState.ADVENTURE);
    }

    static GameObject PlayerInControl(GameState state)
    {
        GameHandler gh = GameHandler.Instance;
        if (gh == null || gh.GetGameState() != state || gh.levelEndDecided || gh.fightWinnerDetermined) return null;
        if (Time.timeScale == 0f) return null;   // paused or a menu is open
        GameObject p = gh.GetAnyInGameHumanPlayer();
        if (p == null) return null;
        DynamicObject d = p.GetComponent<DynamicObject>();
        return d != null && !d.GetIsDead() ? p : null;
    }

    // talking to somebody or browsing the shop: effects wait until it is over
    static bool IsTalking(GameObject p)
    {
        DynamicObject d = p != null ? p.GetComponent<DynamicObject>() : null;
        return d != null && d.isTalking;
    }

    // per frame (from ApMod.Update)
    public static void Update()
    {
        float now = Time.realtimeSinceStartup;
        Tick(now);
        if (pending.Count == 0 || now < nextFire) return;
        GameObject p = PlayerInControl();
        if (IsTalking(p)) return;
        // adventure: the next effect in receive order. Tournament match: the next boost; traps keep waiting.
        int pick = -1;
        if (p != null) pick = 0;
        else
        {
            p = PlayerInControl(GameState.TOURNAMENT_MATCH);
            if (p == null) return;
            for (int i = 0; i < pending.Count && pick < 0; i++) if (IsBoost(pending[i].Value)) pick = i;
            if (pick < 0) return;
        }
        int index = pending[pick].Key;
        string key = pending[pick].Value;
        pending.RemoveAt(pick);
        nextFire = now + Gap;
        ApMod.TrapFired(index);
        try { Fire(key, p, now); }
        catch (Exception e) { UnityEngine.Debug.Log("[AP] trap " + key + " failed: " + e); }
    }

    static void Fire(string key, GameObject p, float now)
    {
        switch (key)
        {
            case "damage": Damage(p, 45f); ApMod.Notify("Damage Trap! +45% damage.", true); break;
            case "enemy": EnemyDrop(p); break;
            case "shuffle": ShuffleParts(p); break;
            case "gravity":
                BasicMotionScript bm = p.GetComponent<BasicMotionScript>();
                if (bm != null && bm.m != null)
                {
                    bool already = false;
                    foreach (KeyValuePair<BasicMotionScript, float> kv in heavy) if (kv.Key == bm) already = true;
                    if (!already) { heavy.Add(new KeyValuePair<BasicMotionScript, float>(bm, bm.m.gravity)); bm.m.gravity *= 2.2f; }
                }
                gravityUntil = now + 15f;
                ApMod.Notify("Gravity Trap! Everything is heavy for 15 seconds.", true);
                break;
            case "reverse": reverseUntil = now + 15f; ApMod.Notify("Reverse Trap! Left is right for 15 seconds.", true); break;
            case "overclock":
                overclockOn = true;
                overclockUntil = now + OverclockTime;
                ApMod.Notify("Overclock! Your hits do 1.5x damage for 30 seconds.", false);
                break;
            default: UnityEngine.Debug.Log("[AP] unknown trap " + key); break;
        }
    }

    static void Damage(GameObject p, float amount)
    {
        DynamicObject d = p.GetComponent<DynamicObject>();
        if (d != null) d.SetDamage(d.GetDamage() + amount);
    }

    static void EnemyDrop(GameObject p)
    {
        LevelScript ls = LevelScript.Instance;
        List<FamilyScript> fams = new List<FamilyScript>();
        if (ls != null && ls.familyData != null)
            foreach (FamilyScript f in ls.familyData)
                if (f != null && f.prefab != null) fams.Add(f);
        if (fams.Count == 0)
        {
            // hubs have no enemies: hurt instead
            Damage(p, 30f);
            ApMod.Notify("Enemy Trap! Nobody was around, so it bit you instead (+30% damage).", true);
            return;
        }
        Vector3 at = p.transform.position;
        int n = 3;
        for (int i = 0; i < n; i++)
        {
            FamilyScript f = fams[UnityEngine.Random.Range(0, fams.Count)];
            float dx = (i - 1) * 3f + UnityEngine.Random.Range(-0.5f, 0.5f);
            f.CreateMember(new Vector2(at.x + (dx == 0f ? 3f : dx), at.y + 4f));
        }
        ApMod.Notify("Enemy Trap! Company has arrived.", true);
    }

    static readonly Dictionary<string, BodyPartScript> partCache = new Dictionary<string, BodyPartScript>();

    static BodyPartScript PartPrefab(string name)
    {
        BodyPartScript bp;
        if (partCache.TryGetValue(name, out bp)) return bp;
        GameObject g = Resources.Load("Parts/BodyParts/" + name) as GameObject;
        bp = g != null ? g.GetComponent<BodyPartScript>() : null;
        partCache[name] = bp;
        return bp;
    }

    static void ShuffleParts(GameObject p)
    {
        CreatureScript c = p.GetComponent<CreatureScript>();
        Save save = GameHandler.save;
        if (c == null || c.partSpots == null || save == null || save.partCollection == null) return;
        Build b = c.GetBuild();
        int changed = 0;
        for (int i = 0; i < c.partSpots.Length && i < b.parts.Length; i++)
        {
            List<string> fits = new List<string>();
            foreach (string name in save.partCollection)
            {
                BodyPartScript bp = PartPrefab(name);
                if (bp != null && bp.FitsOn(c.partSpots[i].type)) fits.Add(name);
            }
            if (fits.Count == 0) continue;
            string pick = fits[UnityEngine.Random.Range(0, fits.Count)];
            if (pick != b.parts[i]) changed++;
            b.parts[i] = pick;
        }
        for (int j = 0; j < b.slotSpecialAbility.Length; j++) b.slotSpecialAbility[j] = string.Empty;
        c.SetBuild(b);
        c.ResetSASlots();
        ApMod.Notify(changed > 0 ? "Part Shuffle Trap! Your parts got mixed up." : "Part Shuffle Trap! ...but you only own default parts.", true);
    }

    // timed effects
    static void Tick(float now)
    {
        if (overclockOn && now >= overclockUntil)
        {
            overclockOn = false;
            ApMod.Notify("Overclock wore off.", false);
        }
        if (heavy.Count > 0 && now >= gravityUntil)
        {
            foreach (KeyValuePair<BasicMotionScript, float> kv in heavy)
                if (kv.Key != null && kv.Key.m != null) kv.Key.m.gravity = kv.Value;
            heavy.Clear();
        }
    }

    static void EndAll()
    {
        float now = Time.realtimeSinceStartup;
        gravityUntil = reverseUntil = overclockUntil = 0f;
        Tick(now);
    }

    public static bool Reversed { get { return Time.realtimeSinceStartup < reverseUntil; } }

    // DeathLink
    // Patched at the top of DynamicObject.Die: a human player losing a life in the adventure.
    public static void OnDie(DynamicObject d)
    {
        if (ReceivingDeath || d == null || !d.human || d.GetIsDead()) return;
        if (!ApMod.SlotReady || !ApMod.DeathLink) return;
        GameHandler gh = GameHandler.Instance;
        if (gh == null || gh.GetGameState() != GameState.ADVENTURE || gh.levelEndDecided) return;
        if (Time.realtimeSinceStartup < ignoreOwnDeathUntil) return;
        // death_link_trigger game_over: only a game over is shared. Die() is about to take a life (unless the
        // fight is already decided), so this death counts when it leaves the player with none
        int left = d.GetLives() - (gh.fightWinnerDetermined ? 0 : 1);
        if (left > 0 && !ApMod.DeathLinkEveryDeath) return;
        ApMod.SendDeath();
    }

    public static void ReceiveDeath(string source, string cause)
    {
        GameObject p = PlayerInControl();
        if (p == null)
        {
            ApMod.Notify("DeathLink: " + cause + " (you were safe outside the adventure)", true);
            return;
        }
        // the shop does not notice its customer dying: its screen would stay open and keep taking the respawned
        // player's input
        if (ApHooks.IsShopping())
        {
            ApMod.Notify("DeathLink: " + cause + " (you were safe in the shop)", true);
            return;
        }
        ApMod.Notify("DeathLink: " + cause, true);
        ignoreOwnDeathUntil = Time.realtimeSinceStartup + 3f;
        ReceivingDeath = true;
        try { p.GetComponent<DynamicObject>().Die(); }
        finally { ReceivingDeath = false; }
    }

}
