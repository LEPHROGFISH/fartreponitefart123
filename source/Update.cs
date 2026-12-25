using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

// Asks GitHub which version is newest and says so when this one is behind.
public partial class CheatMenu
{
    const string VersionUrl = "https://raw.githubusercontent.com/LEPHROGFISH/fartreponitefart123/main/VERSION.txt";
    static string newVersion;      // null while up to date, or when the check couldn't reach GitHub

    static bool InMatch => Match.Now && Match.Now.At > Match.Stage.Lobby;
    static string UpdateText => "Cheat menu update available: " + newVersion + ". Close the game and run Install.bat.";

    IEnumerator CheckForUpdate()
    {
        while (true)
        {
            using (var web = UnityWebRequest.Get(VersionUrl))
            {
                web.timeout = 10;
                yield return web.SendWebRequest();
                if (web.result == UnityWebRequest.Result.Success
                    && Version.TryParse(web.downloadHandler.text.Trim(), out var latest) && latest > Info.Metadata.Version)
                {
                    if (newVersion == null) Logger.LogInfo("Update available: " + latest);
                    newVersion = latest.ToString();
                }
            }
            yield return new WaitForSecondsRealtime(600f);
        }
    }

    // Shown on the game's menus and in the lobby, not over a running match.
    void DrawUpdate()
    {
        if (newVersion == null || InMatch) return;
        Styles();
        var old = GUI.matrix;
        float k = Scale;
        GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
        var r = new Rect(Screen.width / k / 2f - 240f, 12f, 480f, 34f);
        Fill(r, new Color(0.08f, 0.08f, 0.1f, 0.92f), Round(17f));
        Edge(r, Accent, Round(17f));
        Label(r, UpdateText, centred);
        GUI.matrix = old;
    }
}
