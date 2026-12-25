using System;
using System.Collections.Generic;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

// Cheat menu for Build and Fight. F1 opens it. F4 fly, F5 teleport to crosshair. All rebindable in the Keys tab.
// Everything here only works in Bots Only, or while everyone else in the lobby is in your party,
// and nothing that hurts or aims ever targets a real player.
[BepInPlugin("local.buildandfight.cheatmenu", "Cheat Menu", "7.3.0")]
public partial class CheatMenu : BaseUnityPlugin
{
    static bool open;
    // combat
    static bool aimbot, aimAlways, oneShot, rapid, noRecoil;
    static float fov = 200f, smooth = 1f;
    static bool wallCheck = true, predict = true;
    static Fighter locked;
    // sandbox: a custom mode for Bots Only matches
    static BepInEx.Configuration.ConfigEntry<bool> sandbox;
    static bool botsArmed = true, spawning;
    static int botNumber;
    static int lockedFrame;
    static readonly Dictionary<Fighter, (Vector3 at, Vector3 speed)> motion = new Dictionary<Fighter, (Vector3, Vector3)>();
    // visuals
    static bool esp, lines, chestEsp;
    // movement
    static bool fly, noclip, noFall;
    static float speed = 1f, jump = 1f, flySpeed = 18f;
    // player
    static bool god, ammo, builds, items, freeze;

    static Match cheatedMatch;   // a match where cheats were used gives no XP or wins
    static float fallSafeUntil;
    static int rarity = 4;
    static readonly Dictionary<PlayerMotor, float> baseJump = new Dictionary<PlayerMotor, float>();

    CursorLockMode lockWas;

    class Bind
    {
        public string Name;
        public BepInEx.Configuration.ConfigEntry<string> Key, Pad;
        ButtonControl KeyControl => Key.Value == "" ? null : InputSystem.FindControl(Key.Value) as ButtonControl;
        ButtonControl PadControl => Pad.Value == "" || Gamepad.current == null ? null : Gamepad.current.TryGetChildControl<ButtonControl>(Pad.Value);
        public bool Down => (KeyControl?.wasPressedThisFrame ?? false) || (PadControl?.wasPressedThisFrame ?? false);
        public bool Held => (KeyControl?.isPressed ?? false) || (PadControl?.isPressed ?? false);
    }

    static readonly List<Bind> binds = new List<Bind>();
    static Bind menuKey, flyKey, teleportKey, aimKey, aimbotKey, espKey, godKey, noclipKey, killKey;

    static Bind capture;          // the bind waiting for a new button
    static bool captureIsPad;
    static int captureFrame;
    static float captureUntil;

    static bool swallow;
#if PREVIEW
    static float previewAt;
#endif          // hide controller buttons from the game until they are let go

    static readonly AccessTools.FieldRef<Match, MatchMode> Mode = AccessTools.FieldRefAccess<Match, MatchMode>("mode");
    static readonly AccessTools.FieldRef<PlayerGuns, int[]> Ammo = AccessTools.FieldRefAccess<PlayerGuns, int[]>("ammo");
    static readonly AccessTools.FieldRef<PlayerGuns, int[]> Traps = AccessTools.FieldRefAccess<PlayerGuns, int[]>("traps");
    static readonly AccessTools.FieldRef<PlayerMotor, float> Jump = AccessTools.FieldRefAccess<PlayerMotor, float>("jumpHeight");


    static bool Enemy(Fighter f) =>
        f && f != Fighter.Me && !f.Out && !f.Away && !Teams.Mates(f, Fighter.Me);

    static bool BotEnemy(Fighter f) => Enemy(f) && !f.Real;

    static bool Sandbox => sandbox.Value && Allowed;

    static bool AnyOn => sandbox.Value || gravity != 1f || botDamage != 1f || stormSpeed != 1f || stormDamage != 1f || stormPaused || aimbot || oneShot || rapid || noRecoil || esp || chestEsp || fly || noFall
        || speed > 1f || jump > 1f || god || ammo || builds || items || freeze;

    static void Used() => cheatedMatch = Match.Now;

    Bind Add(string name, string key, string pad)
    {
        var b = new Bind { Name = name, Key = Config.Bind("Keyboard", name, key), Pad = Config.Bind("Controller", name, pad) };
        binds.Add(b);
        return b;
    }

    void Awake()
    {
        LoadTheme();
        sandbox = Config.Bind("Sandbox", "Enabled", false, "No automatic bots, no storm, match never ends");
        menuKey = Add("Open menu", "<Keyboard>/f1", "");
        flyKey = Add("Fly", "<Keyboard>/f4", "");
        teleportKey = Add("Teleport to crosshair", "<Keyboard>/f5", "");
        aimKey = Add("Aimbot hold", "<Mouse>/rightButton", "leftTrigger");
        aimbotKey = Add("Toggle aimbot", "", "");
        espKey = Add("Toggle ESP", "", "");
        godKey = Add("Toggle god mode", "", "");
        noclipKey = Add("Toggle noclip", "", "");
        killKey = Add("Kill all bots", "", "");
        LoadRespawn();
        LoadUpdates();
        Patch();
        Logger.LogInfo("Cheat Menu loaded. Press F1.");
#if PREVIEW
        open = true;
#endif
        ready = true;
    }

    void Update()
    {
#if PREVIEW
        if (Time.unscaledTime > previewAt) { previewAt = Time.unscaledTime + 6f; if (previewAt > 12f) Turn(1); }
#endif
        UpdateTick();
        if (!enabled) return;      // a new version has just taken over
        Hotkeys();
        SyncAutoBots();
        if (!Allowed) return;
        Track();
        SandboxUpdate();
        MatchUpdate();
        if (AnyOn) Used();
        if (fly) fallSafeUntil = Time.time + 8f;

        var me = Fighter.Me;
        if (me && me.Motor)
        {
            if (!baseJump.ContainsKey(me.Motor)) baseJump[me.Motor] = Jump(me.Motor);
            Jump(me.Motor) = baseJump[me.Motor] * jump;
        }

        var guns = PlayerGuns.Mine;
        if (!guns) return;
        var held = guns.Current;
        if (ammo)
        {
            var pockets = Ammo(guns);
            for (int i = 0; i < pockets.Length; i++) pockets[i] = 999;
            if (held != null && held.gun) held.loaded = held.gun.magazine;
        }
        if (items)
        {
            for (int i = 0; i < 5; i++)
                if (guns[i] != null && guns[i].heal) guns[i].count = guns[i].heal.stack;
            if (DropKit.Now) Traps(guns)[(int)TrapKind.LaunchPad] = DropKit.Of(TrapKind.LaunchPad).most;
        }
        if (builds && guns.Bag) FillMaterials(guns);
    }

    void LateUpdate()
    {
        if (!open) return;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void Hotkeys()
    {
        if (swallow && !open && !AnyPadButton()) swallow = false;
        if (capture != null) { Capture(); return; }

        if (menuKey.Down) Toggle();
        if (Allowed)
        {
            if (flyKey.Down) fly = !fly;
            if (teleportKey.Down) TeleportToAim();
            if (aimbotKey.Down) aimbot = !aimbot;
            if (espKey.Down) esp = !esp;
            if (godKey.Down) god = !god;
            if (noclipKey.Down) noclip = !noclip;
            if (killKey.Down) KillBots();
        }
        if (open) Navigate();
    }

    void Toggle()
    {
        open = !open;
        if (open) { lockWas = Cursor.lockState; swallow = true; }
        else { dragging = moving = null; Cursor.lockState = lockWas; Cursor.visible = lockWas != CursorLockMode.Locked; }
    }

    // D-pad, left stick or arrows move and adjust, A or Enter presses, LB/RB or PageUp/PageDown change tab, B closes.
    void Navigate()
    {
        var k = Keyboard.current;
        var g = Gamepad.current;
        if (g != null && g.buttonEast.wasPressedThisFrame) { Toggle(); return; }

        if ((g != null && g.rightShoulder.wasPressedThisFrame) || (k != null && k.pageDownKey.wasPressedThisFrame)) { Turn(1); return; }
        if ((g != null && g.leftShoulder.wasPressedThisFrame) || (k != null && k.pageUpKey.wasPressedThisFrame)) { Turn(-1); return; }

        var dir = Vector2.zero;
        if (g != null) dir = g.dpad.ReadValue() + g.leftStick.ReadValue();
        if (k != null)
            dir += new Vector2((k.rightArrowKey.isPressed ? 1 : 0) - (k.leftArrowKey.isPressed ? 1 : 0),
                               (k.upArrowKey.isPressed ? 1 : 0) - (k.downArrowKey.isPressed ? 1 : 0));

        if (rows.Count == 0) return;
        selected = Mathf.Clamp(selected, 0, rows.Count - 1);
        if (dir.magnitude < 0.5f) repeatAt = 0f;
        else if (Time.unscaledTime >= repeatAt)
        {
            repeatAt = Time.unscaledTime + (repeatAt == 0f ? 0.35f : 0.1f);
            if (Mathf.Abs(dir.y) > Mathf.Abs(dir.x))
            {
                selected = (selected + (dir.y > 0 ? -1 : 1) + rows.Count) % rows.Count;
                follow = true;
            }
            else
            {
                var r = rows[selected];
                if (r.Set != null) r.Set(Mathf.Clamp(r.Value + Mathf.Sign(dir.x) * (r.Max - r.Min) / 20f, r.Min, r.Max));
                else if (r.Pick != null) r.Pick((r.Index + (dir.x > 0 ? 1 : -1) + r.Options.Length) % r.Options.Length);
            }
        }

        if ((g != null && g.buttonSouth.wasPressedThisFrame) ||
            (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)))
            rows[selected].Press?.Invoke();
    }

    static readonly string[] PadButtons =
    {
        "buttonSouth", "buttonEast", "buttonWest", "buttonNorth", "leftShoulder", "rightShoulder",
        "leftTrigger", "rightTrigger", "leftStickPress", "rightStickPress", "select", "start",
        "dpad/up", "dpad/down", "dpad/left", "dpad/right"
    };

    static bool AnyPadButton()
    {
        var g = Gamepad.current;
        if (g == null) return false;
        foreach (var name in PadButtons)
            if (g.TryGetChildControl<ButtonControl>(name)?.isPressed ?? false) return true;
        return false;
    }

    static void StartCapture(Bind b, bool pad)
    {
        capture = b;
        captureIsPad = pad;
        captureFrame = Time.frameCount;
        captureUntil = Time.unscaledTime + 6f;
    }

    // Esc cancels, Backspace clears, and it gives up after 6 seconds.
    static void Capture()
    {
        if (Time.frameCount <= captureFrame) return;
        var k = Keyboard.current;
        var entry = captureIsPad ? capture.Pad : capture.Key;

        if (Time.unscaledTime > captureUntil || (k != null && k.escapeKey.wasPressedThisFrame)) { capture = null; return; }
        if (k != null && k.backspaceKey.wasPressedThisFrame)
        {
            if (capture != menuKey || captureIsPad) entry.Value = "";   // the menu always keeps a keyboard key
            capture = null;
            return;
        }

        string found = null;
        if (captureIsPad)
        {
            var g = Gamepad.current;
            foreach (var name in PadButtons)
                if (g?.TryGetChildControl<ButtonControl>(name)?.wasPressedThisFrame ?? false) found = name;
        }
        else
        {
            if (k != null)
                foreach (var key in k.allKeys)
                    if (key != null && key.wasPressedThisFrame) found = "<Keyboard>/" + key.name;
            var m = Mouse.current;
            if (m != null)
                foreach (var name in new[] { "rightButton", "middleButton", "forwardButton", "backButton" })
                    if (m.TryGetChildControl<ButtonControl>(name)?.wasPressedThisFrame ?? false) found = "<Mouse>/" + name;
        }
        if (found == null) return;
        entry.Value = found;
        capture = null;
    }

    static void Track()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        foreach (var f in Fighter.All)
        {
            if (!BotEnemy(f)) continue;
            var at = f.transform.position;
            var speed = Vector3.zero;
            if (motion.TryGetValue(f, out var was))
            {
                var now = (at - was.at) / dt;
                if (now.magnitude < 60f) speed = Vector3.Lerp(was.speed, now, 1f - Mathf.Exp(-12f * dt));   // ignore teleports
            }
            motion[f] = (at, speed);
        }
    }

    static bool Visible(Camera cam, Fighter f) =>
        !Physics.Linecast(cam.transform.position, f.Head, out var hit, -257, QueryTriggerInteraction.Ignore)
        || hit.transform.IsChildOf(f.transform) || (Fighter.Me && hit.transform.IsChildOf(Fighter.Me.transform));

    // Where to point so a travelling bullet meets the target: lead its movement and allow for bullet drop.
    static Vector3 Predict(Fighter f, WeaponInfo gun, Vector3 from)
    {
        var head = f.Head;
        if (!predict || !gun || gun.speed <= 0f || gun.bounces) return head;
        var speed = motion.TryGetValue(f, out var m) ? m.speed : Vector3.zero;
        var point = head;
        for (int i = 0; i < 4; i++)
        {
            float t = Vector3.Distance(from, point) / gun.speed;
            point = head + speed * t + Vector3.up * (0.5f * gun.drop * t * t);
        }
        return point;
    }

    static void FillMaterials(PlayerGuns guns)
    {
        var bag = guns.Bag;
        bool quiet = bag.Quiet;
        bag.Quiet = true;
        foreach (BuildMaterial m in Enum.GetValues(typeof(BuildMaterial))) bag.Gain(m, 9999);
        bag.Quiet = quiet;
    }

    static void Teleport(Vector3 where)
    {
        var me = Fighter.Me;
        if (!me || !me.Motor || me.Motor.Flown) return;   // not while on the bus or skydiving
        Used();
        fallSafeUntil = Time.time + 8f;
        me.Motor.MoveTo(where, me.transform.eulerAngles.y);
    }

    static void TeleportToAim()
    {
        var cam = Camera.main;
        if (!cam || !Fighter.Me) return;
        if (PlayerGuns.First(cam.transform.position, cam.transform.forward, 1500f, Fighter.Me.transform, out var hit))
            Teleport(hit.point + hit.normal * 0.8f + Vector3.up * 0.2f);
    }

    static void Nearest(IEnumerable<Vector3> spots)
    {
        if (!Fighter.Me) return;
        Vector3 from = Fighter.Me.transform.position, best = default;
        float near = float.MaxValue;
        foreach (var p in spots)
        {
            float d = (p - from).sqrMagnitude;
            if (d < near) { near = d; best = p; }
        }
        if (near < float.MaxValue) Teleport(best);
    }

    static List<Vector3> BotSpots()
    {
        var list = new List<Vector3>();
        foreach (var f in Fighter.All)
            if (BotEnemy(f)) list.Add(f.transform.position - f.transform.forward * 3f + Vector3.up);
        return list;
    }

    static List<Vector3> ChestSpots()
    {
        var list = new List<Vector3>();
        foreach (var c in Chest.All)
            if (c && !c.IsOpen) list.Add(c.transform.position + Vector3.up * 1.5f);
        return list;
    }

    void OnGUI()
    {
        if (Allowed)
        {
            if (esp || chestEsp) DrawEsp();
            if (aimbot)
                GUI.Label(new Rect(20, Screen.height - 30, 400, 24), aimAlways ? "Aimbot: on" : "Aimbot: hold " + Short(aimKey.Key.Value) + " / " + Short(aimKey.Pad.Value));
        }
        DrawUpdate();
        if (!open) return;
        if (Event.current.type == EventType.Layout) Build();
        DrawMenu();
    }

    // The match counts as in flight until the bus is gone, even for someone who has already landed.
    static bool Playing => Match.Live && Match.Now.At != Match.Stage.Over;

    static bool OnIsland => Playing && Fighter.Me && !Fighter.Me.Motor.Flown;

    static Vector3 Spot(Vector3 near) =>
        (Vector3)AccessTools.Method(typeof(Match), "Spot").Invoke(null, new object[] { near });

    static void BringBots()
    {
        Used();
        var near = Fighter.Me.transform.position;
        foreach (var f in Fighter.All.ToArray())
            if (BotEnemy(f) && Online.Mine(f)) f.Motor.MoveTo(Spot(near), f.transform.eulerAngles.y);
    }

    void DrawEsp()
    {
        var cam = Camera.main;
        if (!cam || !Fighter.Me) return;
        var old = GUI.color;
        Vector3 mine = Fighter.Me.transform.position;

        if (esp)
            foreach (var f in Fighter.All)
            {
                if (!Enemy(f)) continue;
                Vector3 head = cam.WorldToScreenPoint(f.Head + Vector3.up * 0.25f);
                Vector3 feet = cam.WorldToScreenPoint(f.transform.position);
                if (head.z <= 0f || feet.z <= 0f) continue;

                float h = Mathf.Max(8f, head.y - feet.y);
                float w = h * 0.5f;
                float x = feet.x - w / 2f;
                float y = Screen.height - head.y;

                GUI.color = f.Down ? Color.yellow : Visible(cam, f) ? Color.green : Color.red;
                Box(x, y, w, h);
                int far = (int)Vector3.Distance(mine, f.transform.position);
                GUI.Label(new Rect(x, y - 20, 220, 20), f.Title + "  " + far + "m  " + (int)f.Life.Health + "hp");
                if (lines) Line(new Vector2(Screen.width / 2f, Screen.height), new Vector2(feet.x, Screen.height - feet.y));
            }

        if (chestEsp)
        {
            GUI.color = new Color(1f, 0.8f, 0.2f);
            foreach (var c in Chest.All)
            {
                if (!c || c.IsOpen) continue;
                int far = (int)Vector3.Distance(mine, c.transform.position);
                if (far > 150) continue;
                var p = cam.WorldToScreenPoint(c.transform.position + Vector3.up * 0.5f);
                if (p.z <= 0f) continue;
                GUI.Label(new Rect(p.x - 30, Screen.height - p.y, 160, 20), c.Kind + " " + far + "m");
            }
        }
        GUI.color = old;
    }

    static void Line(Vector2 a, Vector2 b)
    {
        var old = GUI.matrix;
        float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
        GUIUtility.RotateAroundPivot(angle, a);
        GUI.DrawTexture(new Rect(a.x, a.y, Vector2.Distance(a, b), 1f), Texture2D.whiteTexture);
        GUI.matrix = old;
    }

    static void Box(float x, float y, float w, float h)
    {
        var t = Texture2D.whiteTexture;
        GUI.DrawTexture(new Rect(x, y, w, 2), t);
        GUI.DrawTexture(new Rect(x, y + h, w, 2), t);
        GUI.DrawTexture(new Rect(x, y, 2, h), t);
        GUI.DrawTexture(new Rect(x + w, y, 2, h + 2), t);
    }

    static class Patches
    {
        // While the menu is open the game treats it like its own inventory: clicks don't fire or turn the camera.
        [HarmonyPostfix, HarmonyPatch(typeof(Hud), nameof(Hud.Busy), MethodType.Getter)]
        static void Busy(ref bool __result) => __result |= open;

        [HarmonyPrefix, HarmonyPatch(typeof(Fighter), nameof(Fighter.Hurt))]
        static bool Hurt(Fighter __instance, ref float amount, Fighter by, How how, bool told)
        {
            if (!Allowed) return true;
            if (!told && by && !by.Real && __instance.Real) amount *= botDamage;
            if (how == How.Storm) amount *= stormDamage;
            if (__instance == Fighter.Me)
                return !(god || Time.time < respawnSafeUntil || (how == How.Fall && (noFall || Time.time < fallSafeUntil)));
            if (oneShot && by && by == Fighter.Me && !__instance.Real) amount = 10000f;
            return true;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(Profile), nameof(Profile.Finish))]
        static bool NoStats() => !(Match.Now && Match.Now == cheatedMatch);

        [HarmonyPrefix, HarmonyPatch(typeof(BotBrain), "Update")]
        static bool Freeze() => !(freeze && Allowed && Match.Now.At == Match.Stage.Island);

        [HarmonyPrefix, HarmonyPatch(typeof(PlayerMotor), nameof(PlayerMotor.Tick))]
        static bool Fly(PlayerMotor __instance, float dt)
        {
            var me = Fighter.Me;
            var k = Keyboard.current;
            if (!fly || !Allowed || !me || me.Motor != __instance || __instance.Flown || !__instance.Solid || me.Down) return true;

            var stick = open ? Vector2.zero : __instance.Stick;
            float yaw = __instance.Controls.Yaw;
            var move = Quaternion.Euler(0f, yaw, 0f) * new Vector3(stick.x, 0f, stick.y);
            if (!open && __instance.Controls.Held(PlayerControls.Key.Jump)) move += Vector3.up;
            if (!open && (__instance.Controls.Held(PlayerControls.Key.Crouch) || (k != null && k.leftCtrlKey.isPressed))) move += Vector3.down;
            var velocity = move * flySpeed * (__instance.Controls.Held(PlayerControls.Key.Sprint) ? 2.5f : 1f);

            if (InParty) velocity = Vector3.ClampMagnitude(velocity, 80f);
            var at = __instance.transform.position;
            if ((Mathf.Abs(at.x) > 1500f && at.x * velocity.x > 0f) || (Mathf.Abs(at.z) > 1500f && at.z * velocity.z > 0f)
                || (at.y > 1500f && velocity.y > 0f)) velocity = Vector3.zero;   // positions past 1.6 km can't be sent

            if (noclip)
            {
                __instance.transform.position += velocity * dt;
                __instance.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                Physics.SyncTransforms();
            }
            else __instance.Carry(velocity, yaw, dt);
            return false;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlayerMotor), nameof(PlayerMotor.Tick))]
        static void Speed(PlayerMotor __instance, float dt)
        {
            var me = Fighter.Me;
            if (speed <= 1f || fly || !Allowed || !me || me.Motor != __instance
                || __instance.Flown || __instance.Still || !__instance.Solid) return;
            var v = __instance.Velocity;
            v.y = 0f;
            __instance.Nudge(v * (speed - 1f) * dt);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlayerGuns), "Shoot")]
        static void Shot(PlayerGuns __instance, Item it, ref float ___nextShot, ref float ___bloom, ref Vector3 ___kickSpeed)
        {
            if (!Allowed || __instance != PlayerGuns.Mine) return;
            if (rapid) { ___nextShot = Time.time + 0.05f; it.ready = 0f; }
            if (noRecoil) { ___bloom = 0f; ___kickSpeed = Vector3.zero; }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlayerGuns), "Spread", MethodType.Getter)]
        static void Spread(PlayerGuns __instance, ref float __result)
        {
            if (noRecoil && Allowed && __instance == PlayerGuns.Mine) __result = 0f;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(ThirdPersonCamera), nameof(ThirdPersonCamera.Punch))]
        static bool Punch() => !(noRecoil && Allowed);

        // Sandbox mode: start empty, keep the storm away, and never declare a winner.
        [HarmonyPostfix, HarmonyPatch(typeof(Match), "OnEnable")]
        static void NoAutoBots(Match __instance, ref Vector2Int ___bots)
        {
            usualBots[__instance] = ___bots;
            if (Sandbox) ___bots = Vector2Int.zero;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(Match), "Settle")]
        static void NoWinner(ref int ___started) { if (Sandbox) ___started = 0; }

        // Keep bots we spawn running on this PC, where they are set up.
        [HarmonyPostfix, HarmonyPatch(typeof(Online), "Least")]
        static void OwnBots(ref int __result) { if (spawning) __result = Online.Me; }

        // Send a locked-on travelling bullet exactly along the predicted path.
        [HarmonyPrefix, HarmonyPatch(typeof(Projectile), nameof(Projectile.Launch))]
        static void Lead(WeaponInfo g, Vector3 from, ref Vector3 dir, Fighter by)
        {
            if (!predict || !Allowed || !g || g.speed <= 0f || g.bounces || by != Fighter.Me || !locked
                || Time.frameCount - lockedFrame > 1) return;
            dir = (Predict(locked, g, from) - from).normalized;
        }

        // Keep the controller from also driving the game while it is driving the menu.
        [HarmonyPostfix, HarmonyPatch(typeof(Pad), "Pressed")]
        static void PadButton(ref bool __result) => __result &= !(open || swallow);

        [HarmonyPostfix, HarmonyPatch(typeof(Pad), "Dead")]
        static void PadStick(ref Vector2 __result) { if (open) __result = Vector2.zero; }

        [HarmonyPostfix, HarmonyPatch(typeof(ThirdPersonCamera), "Update")]
        static void Aim(ThirdPersonCamera __instance)
        {
            locked = null;
            if (!aimbot || open || Hud.Busy || !Allowed || !Fighter.Me) return;
            if (!aimAlways && !aimKey.Held) return;
            var cam = Camera.main;
            if (!cam) return;

            Fighter best = null;
            float nearest = fov;
            var centre = new Vector2(Screen.width / 2f, Screen.height / 2f);
            var gun = PlayerGuns.Mine ? PlayerGuns.Mine.Current?.gun : null;
            var aimAt = Vector3.zero;
            foreach (var f in Fighter.All)
            {
                if (!BotEnemy(f) || f.Down) continue;
                var point = Predict(f, gun, Fighter.Me.Middle);
                var p = cam.WorldToScreenPoint(f.Head);
                var q = cam.WorldToScreenPoint(point);
                if (p.z <= 0f) continue;
                float off = Mathf.Min(Vector2.Distance(centre, p), Vector2.Distance(centre, q));
                if (off >= nearest || (wallCheck && !Visible(cam, f))) continue;
                best = f;
                aimAt = point;
                nearest = off;
            }
            if (!best) return;
            locked = best;
            lockedFrame = Time.frameCount;

            var angles = Quaternion.LookRotation(aimAt - cam.transform.position).eulerAngles;
            var camera = Traverse.Create(__instance);
            camera.Property("Yaw").SetValue(Mathf.LerpAngle(__instance.Yaw, angles.y, smooth));
            camera.Property("Pitch").SetValue(Mathf.Lerp(__instance.Pitch, Mathf.DeltaAngle(0f, angles.x), smooth));
        }
    }
}
