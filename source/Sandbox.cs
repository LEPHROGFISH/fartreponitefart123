using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Realtime;
using UnityEngine;

// Sandbox rules, bot spawning, floor loot, and the party freeze fix.
public partial class CheatMenu
{
    // Every spawn, kill and removed item is a network message. Doing them a few at a time
    // stops a burst from holding up the movement updates behind it.
    static readonly Queue<Action> jobs = new Queue<Action>();
    static float nextJob, nextRefill, nextSweep;
    static Match jobsFor;

    static int keepAlive, botGun;                       // botGun: 0 random, 1-5 rarity
    static float botHealth = 100f, botShield, botDamage = 1f, gravity = 1f;
    static bool botLoot = true, keepClear;
    static DayNightCycle sky;
    static readonly Dictionary<PlayerMotor, float> baseGravity = new Dictionary<PlayerMotor, float>();
    static readonly AccessTools.FieldRef<PlayerMotor, float> Gravity = AccessTools.FieldRefAccess<PlayerMotor, float>("gravity");

    static bool InParty => Online.On && Online.Others > 0;
    static bool Hosting => Allowed && Online.Leads && OnIsland;

    static void SandboxUpdate()
    {
        if (jobsFor != Match.Now) { jobs.Clear(); jobsFor = Match.Now; }
        if (jobs.Count > 0 && Time.unscaledTime >= nextJob)
        {
            nextJob = Time.unscaledTime + 0.05f;
            for (int i = 0; i < 3 && jobs.Count > 0; i++)
            {
                try { jobs.Dequeue()(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        var me = Fighter.Me;
        if (me && me.Motor)
        {
            if (!baseGravity.ContainsKey(me.Motor)) baseGravity[me.Motor] = Gravity(me.Motor);
            Gravity(me.Motor) = baseGravity[me.Motor] * (Allowed ? gravity : 1f);
        }

        if (!Hosting || jobs.Count > 0) return;
        if (keepAlive > 0 && Time.unscaledTime > nextRefill)
        {
            nextRefill = Time.unscaledTime + 2f;
            int alive = 0;
            foreach (var f in Fighter.All) if (f && !f.Real && !f.Out) alive++;
            if (alive < keepAlive) SpawnBots(keepAlive - alive, false);
        }
        if (keepClear && Time.unscaledTime > nextSweep)
        {
            nextSweep = Time.unscaledTime + 3f;
            ClearLoot(float.MaxValue);
        }
    }

    static void SpawnBots(int count, bool atAim)
    {
        if (!Allowed || !OnIsland) return;
        Used();
        var me = Fighter.Me;
        var aim = Vector3.zero;
        if (atAim)
        {
            var cam = Camera.main;
            if (!cam || !PlayerGuns.First(cam.transform.position, cam.transform.forward, 500f, me.transform, out var hit)) return;
            aim = hit.point + hit.normal * 0.6f + Vector3.up * 0.2f;
        }
        for (int i = 0; i < count; i++)
            jobs.Enqueue(() => SpawnOne(atAim ? aim : (Vector3?)null));
    }

    static void SpawnOne(Vector3? where)
    {
        if (!Allowed || !Fighter.Me || Fighter.All.Count >= 60) return;
        var at = where ?? Spot(Fighter.Me.transform.position);

        Fighter bot;
        spawning = true;
        try { bot = Online.AddBot(Match.Now.BotPrefab, "Sandbox Bot " + ++botNumber, at); }
        finally { spawning = false; }

        // A new bot expects to arrive by bus, so tell it that it has already landed.
        AccessTools.Method(typeof(BotBrain), "OnLanded").Invoke(bot.GetComponent<BotBrain>(), null);
        bot.Life.Told(botHealth, botShield);
        if (!botsArmed || !bot.Guns || !LootSet.Now) return;

        Item item = LootSet.Now.RandomGun();
        if (botGun > 0)
        {
            var want = (Rarity)(botGun - 1);
            item = new Item(item.gun, item.gun.ComesIn(want) ? want : item.gun.Of(want).rarity);
        }
        if (bot.Guns.Take(Loot.Of(item))) bot.Guns.Take(Loot.Of(item.gun.ammo, 200));
    }

    static void KillBots()
    {
        if (!Fighter.Me) return;
        Used();
        foreach (var bot in Fighter.All.ToArray())
        {
            var f = bot;
            if (!BotEnemy(f)) continue;
            jobs.Enqueue(() =>
            {
                if (!f || f.Out || !Fighter.Me) return;
                f.Hurt(10000f, Fighter.Me, How.Rifle, f.Middle, false);
                if (f && !f.Out) f.Hurt(10000f, Fighter.Me, How.Rifle, f.Middle, false);   // finishes a knocked one
            });
        }
    }

    static void RemoveBots()
    {
        Used();
        keepAlive = 0;
        jobs.Clear();
        foreach (var bot in Fighter.All.ToArray())
        {
            var f = bot;
            if (f && !f.Real) jobs.Enqueue(() => { if (f && Match.Now) Match.Now.Leave(f); });
        }
        motion.Clear();
    }

    static void ClearLoot(float within)
    {
        if (!Allowed || !Fighter.Me) return;
        Used();
        var from = Fighter.Me.transform.position;
        foreach (var lying in Pickup.All.ToArray())
        {
            var p = lying;
            if (!p || Vector3.Distance(from, p.transform.position) > within) continue;
            jobs.Enqueue(() =>
            {
                if (!p || !Fighter.Me || !Fighter.Me.Guns) return;
                Online.Took(p, Fighter.Me.Guns, 0);          // tells the rest of the party it is gone
                UnityEngine.Object.Destroy(p.gameObject);
            });
        }
    }

    // ---------------------------------------------------------------- menu

    void FillSandbox(int part)
    {
        if (part == 3) { FillRespawn(); return; }
        // Can be switched on in the lobby, before the match starts.
        if (part == 0)
        {
            card = "Sandbox mode";
            Check("No auto bots or storm", () => sandbox.Value, () => sandbox.Value = !sandbox.Value);
            if (!Showing) return;
        }
        if (!Showing) return;

        if (part == 0)
        {
            card = "World";
            Slider("Gravity x", gravity, 0.15f, 1f, v => gravity = v);
            if (!sky) sky = FindFirstObjectByType<DayNightCycle>();
            if (sky && Online.Leads) Slider("Time of day", sky.Hour, 0f, 23.9f, v => sky.Hour = v);
            card = "Floor loot";
            Button("Clear within 50 m", () => ClearLoot(50f), "Clear");
            Button("Clear the whole map", () => ClearLoot(float.MaxValue), "Clear");
            Check("Keep the floor clear (host)", () => keepClear, () => keepClear = !keepClear);
        }
        else if (part == 2) FillStorm();
        else if (part == 1)
        {
            if (!Online.Leads) return;
#if !PREVIEW
            if (!OnIsland) return;
#endif
            card = "Spawn bots";
            Button("1 at crosshair", () => SpawnBots(1, true), "Spawn");
            Button("1 near me", () => SpawnBots(1, false), "Spawn");
            Button("5 near me", () => SpawnBots(5, false), "Spawn");
            Button("20 near me", () => SpawnBots(20, false), "Spawn");
            Chips("Keep this many alive", new[] { "0", "5", "10", "20" }, keepAlive == 5 ? 1 : keepAlive == 10 ? 2 : keepAlive == 20 ? 3 : 0,
                i => keepAlive = new[] { 0, 5, 10, 20 }[i]);
            card = "New bots";
            Check("Give them guns", () => botsArmed, () => botsArmed = !botsArmed);
            Chips("Gun rarity (? = random)", new[] { "?", "C", "U", "R", "E", "L" }, botGun, i => botGun = i);
            Slider("Health", botHealth, 1f, 100f, v => botHealth = v);
            Slider("Shield", botShield, 0f, 100f, v => botShield = v);
            card = "All bots";
            Slider("Their damage x", botDamage, 0f, 3f, v => botDamage = v);
            Check("Drop loot when beaten", () => botLoot, () => botLoot = !botLoot);
            Check("Freeze", () => freeze, () => freeze = !freeze);
            Button("Bring all to me", BringBots, "Bring");
            Button("Remove all", RemoveBots, "Remove");
        }
    }

    static class NetPatches
    {
        // Movement updates get their own channel, so a pile of kill or loot messages can't stall them.
        [HarmonyPrefix, HarmonyPatch(typeof(PhotonLink), nameof(PhotonLink.Send))]
        static bool MovementLane(byte code, byte[] data, bool sure, LoadBalancingClient ___c)
        {
            if (sure || code != 2 || !Allowed) return true;
            if (___c.InRoom)
                ___c.OpRaiseEvent((byte)(code + 1), data, new RaiseEventOptions { Receivers = ReceiverGroup.Others },
                    new SendOptions { DeliveryMode = DeliveryMode.UnreliableUnsequenced, Channel = 1 });
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(PlayerGuns), nameof(PlayerGuns.DropAll))]
        static bool NoBotLoot(PlayerGuns __instance)
        {
            if (!Allowed || botLoot || !__instance.Motor) return true;
            var who = __instance.Motor.GetComponent<Fighter>();
            return !who || who.Real;
        }
    }
}
