using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

// Cheats work in any lobby, as long as everyone else in it is in your party.
public partial class CheatMenu
{
    static int checkedFrame = -1;
    static bool friendsOnly;

    public static bool Allowed
    {
        get
        {
            if (!Match.Now) return false;
            if (Mode(Match.Now) == MatchMode.BotsOnly) return true;
            if (checkedFrame != Time.frameCount)
            {
                checkedFrame = Time.frameCount;
                friendsOnly = OnlyFriends();
            }
            return friendsOnly;
        }
    }

    static readonly Dictionary<Match, Vector2Int> usualBots = new Dictionary<Match, Vector2Int>();

    // A stranger arriving in the lobby gets the usual bots back.
    static void SyncAutoBots()
    {
        if (!Match.Now || !usualBots.TryGetValue(Match.Now, out var usual)) return;
        Traverse.Create(Match.Now).Field("bots").SetValue(Sandbox ? Vector2Int.zero : usual);
    }

    // Someone who just joined has no body yet, so they count as a stranger until they are known.
    static bool OnlyFriends()
    {
        if (!Online.On) return true;
        var link = AccessTools.Field(typeof(Online), "link").GetValue(null);
        if (link == null) return false;
        var people = Traverse.Create(link).Field("People").GetValue() as IEnumerable<int>
                     ?? Traverse.Create(link).Property("People").GetValue() as IEnumerable<int>;
        if (people == null) return false;

        var body = AccessTools.Method(typeof(Online), "Body");
        foreach (int person in people)
        {
            if (person == Online.Me) continue;
            var other = (NetBody)body.Invoke(null, new object[] { 1000 + person });
            if (!other || !other.Who || string.IsNullOrEmpty(Teams.Party) || other.Who.Party != Teams.Party) return false;
        }
        return true;
    }
}
