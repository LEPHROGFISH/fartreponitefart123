using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

// Respawning. Being beaten is stopped before it happens, so friends simply see you move and heal,
// and nobody's game ever has to bring back an eliminated player.
public partial class CheatMenu
{
    static ConfigEntry<bool> respawn, respawnKeep;
    static ConfigEntry<int> respawnAt;      // 0 random, 1 same place, 2 next to a friend, 3 the saved spot
    static Vector3 mySpot;
    static Match mySpotIn;
    static float respawnSafeUntil;

    void LoadRespawn()
    {
        respawn = Config.Bind("Respawn", "Enabled", false, "Come back instead of being knocked or beaten");
        respawnKeep = Config.Bind("Respawn", "Keep items", true, "Off drops everything where you were beaten");
        respawnAt = Config.Bind("Respawn", "Where", 0, "0 random, 1 same place, 2 next to a friend, 3 saved spot");
    }

    static bool ShouldRespawn(Fighter f, How how) =>
        respawn.Value && how != How.Left && f && f == Fighter.Me && !f.Out && Allowed && Playing;

    static void Respawn()
    {
        var me = Fighter.Me;
        Used();
        if (!respawnKeep.Value && me.Guns) me.Guns.DropAll();
        if (me.Down) me.Rise(null);
        me.Life.Told(me.Life.Most, 0f);
        respawnSafeUntil = Time.time + 3f;
        fallSafeUntil = Time.time + 8f;
        if (!me.Motor.Flown) me.Motor.MoveTo(RespawnSpot(me), me.transform.eulerAngles.y);
        Hud.Feed("You respawned");
    }

    static Vector3 RespawnSpot(Fighter me)
    {
        var at = me.transform.position;
        bool found = false;
        if (respawnAt.Value == 1) found = true;
        else if (respawnAt.Value == 2)
        {
            foreach (var f in Fighter.All)
                if (f && f != me && f.Real && !f.Out && !f.Away) { at = Spot(f.transform.position); found = true; break; }
        }
        else if (respawnAt.Value == 3 && mySpotIn == Match.Now) { at = mySpot; found = true; }

        // Coming back inside the storm would only mean being beaten again.
        if (found && !Storm.Outside(at)) return at;
        return RandomGround(me, out var ground) ? ground : me.transform.position;
    }

    // Solid ground near the middle of the map, or inside the circle once there is a storm.
    static bool RandomGround(Fighter me, out Vector3 ground)
    {
        var centre = new Vector3(0f, 0f, -20f);
        float reach = 160f;
        var storm = Storm.Now;
        if (storm && storm.Up)
        {
            reach = Mathf.Min(reach, storm.Radius * 0.8f);
            if (Storm.Flat(centre, storm.Centre) + reach > storm.Radius) centre = storm.Centre;
        }
        for (int i = 0; i < 40; i++)
        {
            var spot = Random.insideUnitCircle * reach;
            if (!PlayerGuns.First(new Vector3(centre.x + spot.x, 400f, centre.z + spot.y), Vector3.down, 450f, me.transform, out var hit)) continue;
            if (hit.point.y < 1f) continue;      // the sea
            ground = hit.point + Vector3.up * 0.15f;
            return true;
        }
        ground = default;
        return false;
    }

    void FillRespawn()
    {
        card = "Respawn";
        Check("Respawn when beaten", () => respawn.Value, () => respawn.Value = !respawn.Value);
        Check("Keep my items", () => respawnKeep.Value, () => respawnKeep.Value = !respawnKeep.Value);
        card = "Respawn place";
        Chips("Where", new[] { "Random", "Same", "Friend", "Saved" }, Mathf.Clamp(respawnAt.Value, 0, 3), i => respawnAt.Value = i);
        if (!Showing) return;
        Button("Save this spot", () =>
        {
            if (!Fighter.Me) return;
            mySpot = Fighter.Me.transform.position;
            mySpotIn = Match.Now;
            respawnAt.Value = 3;
        }, "Save");
    }

    static class RespawnPatches
    {
        [HarmonyPrefix, HarmonyPatch(typeof(Fighter), nameof(Fighter.Knock))]
        static bool Knock(Fighter __instance, How how) => !Caught(__instance, how);

        [HarmonyPrefix, HarmonyPatch(typeof(Fighter), nameof(Fighter.Finish))]
        static bool Finish(Fighter __instance, How how) => !Caught(__instance, how);

        static bool Caught(Fighter f, How how)
        {
            if (!ShouldRespawn(f, how)) return false;
            Respawn();
            return true;
        }
    }
}
