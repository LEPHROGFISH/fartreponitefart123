using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Mono.Cecil;
using UnityEngine;
using UnityEngine.Networking;

// Keeps the menu up to date from GitHub. A new version is saved for next time and, without
// restarting the game or leaving the match, swapped in for the running one.
public partial class CheatMenu
{
#if LOCALTEST
    static readonly string Source = "file:///" + Environment.GetEnvironmentVariable("CHEATMENU_TEST");
#else
    const string Source = "https://raw.githubusercontent.com/LEPHROGFISH/fartreponitefart123/main";
#endif
    const string Guid = "local.buildandfight.cheatmenu";
    static readonly string[] HarmonyIds = { Guid, Guid + ".net", Guid + ".match", Guid + ".respawn" };

    static ConfigEntry<bool> autoUpdate;
    static Version newVersion;      // null while up to date, or when the check couldn't reach GitHub
    static string updateState = "Not checked yet";
    static string notice;           // short message on screen
    static float noticeUntil;
    static bool ready;              // set at the end of Awake, so the version that loaded this one knows it worked
    static readonly HashSet<Version> refused = new HashSet<Version>();   // did not start, so don't keep trying

    byte[] fetched;                 // a checked download waiting for a good moment
    bool checking, updateNow;
    float nextCheck;

    static Version MyVersion => MetadataHelper.GetMetadata(typeof(CheatMenu)).Version;
    static string DllPath => Path.Combine(Paths.PluginPath, "CheatMenu.dll");
    static bool InMatch => Match.Now && Match.Now.At > Match.Stage.Lobby;

    void LoadUpdates()
    {
        autoUpdate = Config.Bind("Updates", "Automatic", true, "Download and apply new versions by itself, also during a match");
        try { foreach (var old in Directory.GetFiles(Paths.PluginPath, "CheatMenu.dll.old-*")) File.Delete(old); }
        catch (Exception) { }       // one still in use goes next time
    }

    void UpdateTick()
    {
        if (!checking && Time.unscaledTime >= nextCheck) StartCoroutine(CheckForUpdate());
        // Not while the menu is in use, unless the player pressed the button.
        if (fetched != null && capture == null && (updateNow || (autoUpdate.Value && !open))) Apply();
    }

    static string Clean(Version v) => v.ToString(3);

    IEnumerator CheckForUpdate()
    {
        checking = true;
        nextCheck = Time.unscaledTime + 180f;
        using (var web = UnityWebRequest.Get(Source + "/VERSION.txt"))
        {
            web.timeout = 10;
            yield return web.SendWebRequest();
            if (web.result != UnityWebRequest.Result.Success) updateState = "Couldn't reach GitHub";
            else if (Version.TryParse(web.downloadHandler.text.Trim(), out var latest) && latest > MyVersion)
            {
                newVersion = latest;
                updateState = refused.Contains(latest) ? Clean(latest) + " didn't start. Run Install.bat" : Clean(latest) + " is available";
            }
            else { newVersion = null; updateState = "Up to date"; }
        }

        if (newVersion != null && fetched == null && !refused.Contains(newVersion) && (autoUpdate.Value || updateNow))
            using (var web = UnityWebRequest.Get(Source + "/files/BepInEx/plugins/CheatMenu.dll"))
            {
                web.timeout = 60;
                yield return web.SendWebRequest();
                if (web.result != UnityWebRequest.Result.Success) updateState = "Download failed, trying again soon";
                else if (VersionOf(web.downloadHandler.data) == newVersion) fetched = web.downloadHandler.data;
                else updateState = "GitHub is still publishing " + Clean(newVersion);
            }
        checking = false;
    }

    // The version written inside a downloaded file, or null when it isn't a complete copy of this mod.
    static Version VersionOf(byte[] dll)
    {
        try
        {
            using (var file = AssemblyDefinition.ReadAssembly(new MemoryStream(dll)))
            {
                var tag = file.MainModule.Types.SelectMany(t => t.CustomAttributes)
                    .FirstOrDefault(a => a.AttributeType.Name == nameof(BepInPlugin));
                return tag != null && (string)tag.ConstructorArguments[0].Value == Guid
                    ? Version.Parse((string)tag.ConstructorArguments[2].Value) : null;
            }
        }
        catch (Exception) { return null; }
    }

    void Apply()
    {
        var dll = fetched;
        var version = newVersion;
        fetched = null;
        updateNow = false;
        if (version == null) return;

        // 1. Read it in under its own name: the runtime won't load two files with the same one.
        Type next;
        try
        {
            using (var file = AssemblyDefinition.ReadAssembly(new MemoryStream(dll)))
            using (var renamed = new MemoryStream())
            {
                file.Name.Name += "-" + DateTime.Now.Ticks;
                file.Write(renamed);
                next = Assembly.Load(renamed.ToArray()).GetType(nameof(CheatMenu), true);
            }
        }
        catch (Exception e) { Refuse(version, e); return; }

        // 2. Swap. If the new one doesn't get through its Awake, this one carries on.
        StepDown();
        Carry(next);
        Chainloader.PluginInfos.TryGetValue(Guid, out var info);
        Chainloader.PluginInfos.Remove(Guid);
        Component started = null;
        Exception problem = null;
        try { started = gameObject.AddComponent(next); }
        catch (Exception e) { problem = e; }

        if (!started || !(AccessTools.Field(next, "ready")?.GetValue(null) is bool ok && ok))
        {
            foreach (var id in HarmonyIds) new Harmony(id).UnpatchSelf();
            if (started) { ((Behaviour)started).enabled = false; Destroy(started); }
            Chainloader.PluginInfos[Guid] = info;
            Patch();
            enabled = true;
            Refuse(version, problem);
            return;
        }

        // 3. It runs, so keep it for the next start. The loaded file is locked but can be renamed.
        try
        {
            File.WriteAllBytes(DllPath + ".new", dll);
            if (File.Exists(DllPath)) File.Move(DllPath, DllPath + ".old-" + DateTime.Now.Ticks);
            File.Move(DllPath + ".new", DllPath);
        }
        catch (Exception e) { Logger.LogWarning("Running " + Clean(version) + ", but couldn't save it: " + e.Message); }
        Logger.LogInfo("Updated to " + Clean(version) + " while running");
        Destroy(this);
    }

    void Refuse(Version version, Exception e)
    {
        refused.Add(version);
        updateState = Clean(version) + " didn't start. Run Install.bat";
        Logger.LogError("Update " + Clean(version) + " didn't start: " + e);
    }

    // Undo everything this copy changed in the game, so the next one starts from the normal values.
    void StepDown()
    {
        if (open) Toggle();
        enabled = false;
        foreach (var id in HarmonyIds) new Harmony(id).UnpatchSelf();
        foreach (var m in baseJump) if (m.Key) Jump(m.Key) = m.Value;
        foreach (var m in baseGravity) if (m.Key) Gravity(m.Key) = m.Value;
        baseJump.Clear();
        baseGravity.Clear();
        while (jobs.Count > 0)
            try { jobs.Dequeue()(); }
            catch (Exception e) { Logger.LogWarning(e.Message); }
    }

    // Cheats that are on stay on: hand simple settings to the same field in the new version.
    static void Carry(Type next)
    {
        var skip = new HashSet<string> { nameof(open), nameof(swallow), nameof(spawning), nameof(ready), nameof(newVersion),
            nameof(updateState), nameof(notice), nameof(tab), nameof(sub), nameof(checkedFrame) };
        const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var from in typeof(CheatMenu).GetFields(all))
        {
            if (from.IsLiteral || from.IsInitOnly || skip.Contains(from.Name)) continue;
            var t = from.FieldType;
            if (!t.IsPrimitive && t != typeof(Vector3) && t != typeof(Match) && t != typeof(Dictionary<Match, Vector2Int>)) continue;
            var to = next.GetField(from.Name, all);
            if (to == null || to.IsLiteral || to.IsInitOnly || to.FieldType != t) continue;
            to.SetValue(null, from.GetValue(null));
        }
        next.GetField(nameof(notice), all)?.SetValue(null, "Cheat menu updated to " + Clean(newVersion));
        next.GetField(nameof(noticeUntil), all)?.SetValue(null, Time.unscaledTime + 8f);
    }

    static void Patch()
    {
        var parts = new[] { typeof(Patches), typeof(NetPatches), typeof(MatchPatches), typeof(RespawnPatches) };
        for (int i = 0; i < parts.Length; i++) new Harmony(HarmonyIds[i]).PatchAll(parts[i]);
    }

    // On the game's menus and in the lobby. During a match only the short "updated" message shows.
    void DrawUpdate()
    {
        string say = Time.unscaledTime < noticeUntil ? notice : null;
        if (say == null && newVersion != null && !InMatch)
            say = refused.Contains(newVersion) ? "Cheat menu " + updateState
                : autoUpdate.Value ? "Updating the cheat menu to " + Clean(newVersion) + "..."
                : "Cheat menu update available: " + Clean(newVersion) + ". Open Theme > Updates.";
        if (say == null) return;
        Styles();
        var old = GUI.matrix;
        float k = Scale;
        GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
        var r = new Rect(Screen.width / k / 2f - 240f, 12f, 480f, 34f);
        Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f), Round(17f));
        Edge(r, Accent, Round(17f));
        Label(r, say, centred);
        GUI.matrix = old;
    }

    void FillUpdates()
    {
        card = "Version " + Clean(MyVersion) + ": " + updateState;
        Check("Update automatically", () => autoUpdate.Value, () => autoUpdate.Value = !autoUpdate.Value);
        Button(newVersion != null ? "Update now" : "Check now", () => { updateNow = newVersion != null; nextCheck = 0f; },
            checking ? "..." : newVersion != null ? "Update" : "Check");
    }
}
