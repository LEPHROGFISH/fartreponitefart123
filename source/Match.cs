using System;
using HarmonyLib;
using UnityEngine;

// Skipping the wait and the bus, and the sandbox storm settings.
public partial class CheatMenu
{
    static bool skipStart, skipBus;
    static bool stormOn, stormPaused, allowStorm;
    static float stormSpeed = 1f, stormDamage = 1f;

    static readonly AccessTools.FieldRef<AirTravel, float> Countdown = AccessTools.FieldRefAccess<AirTravel, float>("countdown");
    static readonly AccessTools.FieldRef<BusFlight, float> BusAt = AccessTools.FieldRefAccess<BusFlight, float>("at");

    static AirTravel MyAir => Fighter.Me ? Fighter.Me.GetComponent<AirTravel>() : null;
    static bool Waiting => Allowed && Match.Now.At == Match.Stage.Lobby;
    static bool InAir => MyAir && MyAir.Now != AirTravel.Stage.Ground;

    static void MatchUpdate()
    {
        var air = MyAir;
        if (!air || LoadingScreen.Up) return;

        // The host's start applies to the whole party.
        if (skipStart && Waiting && Online.Leads) StartNow();

        if (skipBus && (air.Now == AirTravel.Stage.Riding || air.Now == AirTravel.Stage.Falling || air.Now == AirTravel.Stage.Gliding))
            LandNow();
    }

    static void StartNow()
    {
        if (!Waiting || !Online.Leads) return;
        Used();
        if (Online.On)
        {
            if (Online.Waiting || Online.BusIn <= 1.5f) return;
            var online = AccessTools.Field(typeof(Online), "self").GetValue(null);
            AccessTools.Field(typeof(Online), "busAt").SetValue(online, Online.Now + 1.0);
            AccessTools.Method(typeof(Online), "Clock").Invoke(online, new object[] { 0 });
        }
        else
        {
            var air = MyAir;
            if (air && Countdown(air) > 1f) Countdown(air) = 1f;
        }
    }

    // Straight down onto solid ground near the middle of the map.
    static void LandNow()
    {
        var air = MyAir;
        var me = Fighter.Me;
        if (!air || !me || air.Now == AirTravel.Stage.Ground || air.Now == AirTravel.Stage.Boarding) return;
        Used();
        if (air.Now == AirTravel.Stage.Riding) AccessTools.Method(typeof(AirTravel), "Leave").Invoke(air, null);

        for (int i = 0; i < 40; i++)
        {
            var spot = UnityEngine.Random.insideUnitCircle * 160f;
            if (!PlayerGuns.First(new Vector3(spot.x, 400f, spot.y - 20f), Vector3.down, 450f, me.transform, out var hit)) continue;
            if (hit.point.y < 1f) continue;      // the sea
            me.transform.position = hit.point + Vector3.up * 0.15f;
            Physics.SyncTransforms();
            AccessTools.Method(typeof(AirTravel), "Land").Invoke(air, null);
            fallSafeUntil = Time.time + 8f;
            return;
        }
    }

    // ---------------------------------------------------------------- storm

    static void StormStart()
    {
        var storm = Storm.Now;
        if (!storm || !Match.Now || Match.Now.At != Match.Stage.Island) return;
        stormOn = true;
        storm.Begin();
    }

    static void StormNext()
    {
        var storm = Storm.Now;
        if (storm && storm.At != Storm.Stage.Calm && storm.At != Storm.Stage.Closed)
            Traverse.Create(storm).Property("Left").SetValue(0.01f);
    }

    static void StormClear()
    {
        Used();
        stormOn = stormPaused = false;
        var storm = Storm.Now;
        if (!storm) return;
        var t = Traverse.Create(storm);
        t.Property("At").SetValue(Storm.Stage.Calm);
        t.Property("Index").SetValue(0);
        t.Property("Radius").SetValue(t.Field("outside").GetValue<float>());
    }

    void FillStorm()
    {
        var storm = Storm.Now;
        card = "Storm";
        Check("Storm on", () => storm && storm.At != Storm.Stage.Calm, () => { if (storm && storm.At != Storm.Stage.Calm) StormClear(); else StormStart(); });
        Check("Pause", () => stormPaused, () => stormPaused = !stormPaused);
        Slider("Speed x", stormSpeed, 0.25f, 8f, v => stormSpeed = v);
        Slider("Damage x", stormDamage, 0f, 8f, v => stormDamage = v);
        card = storm ? "Storm now: " + storm.At : "Storm now";
        Button("Start", StormStart, "Start");
        Button("Skip to next stage", StormNext, "Skip");
        Button("Remove", StormClear, "Clear");
    }

    void FillStartCard()
    {
        card = "Match start";
        Check("Skip the wait (host)", () => skipStart, () => skipStart = !skipStart);
        Check("Skip the bus", () => skipBus, () => skipBus = !skipBus);
        Button("Start now (host)", StartNow, "Start");
        Button("Land now", LandNow, "Land");
    }

    static class MatchPatches
    {
        [HarmonyPrefix, HarmonyPatch(typeof(Storm), nameof(Storm.Begin))]
        static bool NoStorm() => !Sandbox || stormOn || allowStorm;

        [HarmonyPrefix, HarmonyPatch(typeof(Storm), "Update")]
        static bool Pace(Storm __instance)
        {
            if (!Allowed || __instance.At == Storm.Stage.Calm) return true;
            if (stormPaused) return false;
            if (stormSpeed != 1f && __instance.At != Storm.Stage.Closed)
                Traverse.Create(__instance).Property("Left").SetValue(__instance.Left - Time.deltaTime * (stormSpeed - 1f));
            return true;
        }

        // Friends follow the host's storm: it starts and clears for them too.
        [HarmonyPrefix, HarmonyPatch(typeof(Storm), nameof(Storm.Step))]
        static void Follow(Storm __instance, int stage)
        {
            if (!Allowed || Online.Leads) return;
            if (stage > 0 && __instance.At == Storm.Stage.Calm)
            {
                allowStorm = true;
                __instance.Begin();
                allowStorm = false;
                stormOn = true;
            }
            // Forming is left alone: a normal storm can start here a moment before the host says so.
            else if (stage == 0 && __instance.At > Storm.Stage.Forming) StormClear();
        }
    }
}
