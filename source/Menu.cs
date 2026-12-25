using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;

// The look of the menu: a glass panel with a sidebar, subtabs and cards. Customised on the Theme page.
public partial class CheatMenu
{
    enum Kind { Tile, Toggle, Slider, Button, Chips }

    // One control. Mouse and controller drive the same list.
    class Row
    {
        public Kind Kind;
        public string Card, Label, Action = "Run", Icon;
        public Action Press;
        public Func<bool> On;
        public float Value, Min, Max;
        public Action<float> Set;
        public string[] Options;          // chips
        public Color[] Colors;            // optional colour for each chip
        public int Index;
        public Action<int> Pick;
        public Rect Area;                 // where it was last drawn, inside the card area
    }

    class Page
    {
        public string Icon, Name;
        public string[] Subs;
    }

    static readonly Page[] Pages =
    {
        new Page { Icon = "aim", Name = "Combat", Subs = new[] { "Aimbot", "Weapons" } },
        new Page { Icon = "eye", Name = "Visuals", Subs = new[] { "ESP" } },
        new Page { Icon = "move", Name = "Move", Subs = new[] { "Movement", "Teleport", "Match start" } },
        new Page { Icon = "user", Name = "Player", Subs = new[] { "Survival" } },
        new Page { Icon = "box", Name = "Spawn", Subs = new[] { "Guns", "Items" } },
        new Page { Icon = "cube", Name = "Sandbox", Subs = new[] { "Setup", "Bots", "Storm" } },
        new Page { Icon = "gear", Name = "Keys", Subs = new[] { "Binds" } },
        new Page { Icon = "palette", Name = "Theme", Subs = new[] { "Style", "Colour" } },
    };

    const float Width = 920, Height = 560;

    static int tab, sub;
    readonly List<Row> rows = new List<Row>();
    int selected;
    float scrollY, scrollMax;
    bool follow;                  // scroll to the selected row after controller or arrow navigation
    float repeatAt;
    string search = "", card = "", dragging, moving;
    Vector2 grab;

    static ConfigEntry<string> accentHex;
    static ConfigEntry<float> opacity, uiScale, corners, posX, posY;
    static ConfigEntry<int> tintChoice, columns;

    static readonly string[] TintNames = { "Smoke", "Warm", "Blue", "Black" };
    static readonly Color[] Tints =
    {
        new Color(0.30f, 0.29f, 0.28f), new Color(0.36f, 0.29f, 0.23f),
        new Color(0.17f, 0.22f, 0.33f), new Color(0.07f, 0.07f, 0.08f)
    };
    static readonly string[] AccentPresets = { "1EAEFF", "8B6CFF", "FF4F8B", "FF8A3D", "34D27B", "F2C230" };

    void LoadTheme()
    {
        accentHex = Config.Bind("Theme", "Accent", "1EAEFF");
        tintChoice = Config.Bind("Theme", "Tint", 0);
        opacity = Config.Bind("Theme", "Opacity", 0.9f);
        uiScale = Config.Bind("Theme", "Size", 1f);
        corners = Config.Bind("Theme", "Roundness", 1f);
        columns = Config.Bind("Theme", "Columns", 3);
        posX = Config.Bind("Theme", "X", 0.5f, "Menu centre, as a part of the screen");
        posY = Config.Bind("Theme", "Y", 0.5f);
    }

    static Color Accent => ColorUtility.TryParseHtmlString("#" + accentHex.Value, out var c) ? c : new Color(0.12f, 0.68f, 1f);

    float Scale => Mathf.Min(Mathf.Clamp(Screen.height / 900f, 0.8f, 2.5f) * Mathf.Clamp(uiScale.Value, 0.6f, 1.6f),
                             Screen.width / (Width + 20f), Screen.height / (Height + 20f));

    // ---------------------------------------------------------------- rows

    Row Add(Kind kind, string label)
    {
        var r = new Row { Kind = kind, Label = label, Card = card };
        rows.Add(r);
        return r;
    }

    void Tile(string label, string icon, Func<bool> on, Action flip)
    {
        var r = Add(Kind.Tile, label);
        r.Icon = icon; r.On = on; r.Press = flip;
    }

    void Check(string label, Func<bool> on, Action flip)
    {
        var r = Add(Kind.Toggle, label);
        r.On = on; r.Press = flip;
    }

    void Button(string label, Action press, string action = "Run")
    {
        var r = Add(Kind.Button, label);
        r.Press = press; r.Action = action;
    }

    void Slider(string label, float value, float min, float max, Action<float> set)
    {
        var r = Add(Kind.Slider, label);
        r.Value = value; r.Min = min; r.Max = max; r.Set = set;
    }

    Row Chips(string label, string[] options, int index, Action<int> pick)
    {
        var r = Add(Kind.Chips, label);
        r.Options = options; r.Index = index; r.Pick = pick;
        r.Press = () => pick((index + 1) % options.Length);
        return r;
    }

    static string Short(string path) => path == "" ? "none" : path.Substring(path.IndexOf('/') + 1);

    bool Showing =>
#if PREVIEW
        true;
#else
        Allowed;
#endif

    void Fill(int page, int part)
    {
        switch (Pages[page].Name)
        {
            case "Combat":
                if (!Showing) return;
                if (part == 0)
                {
                    card = "Aim";
                    Tile("Aimbot", "aim", () => aimbot, () => aimbot = !aimbot);
                    Tile("Wall check", "eye", () => wallCheck, () => wallCheck = !wallCheck);
                    Tile("Prediction", "move", () => predict, () => predict = !predict);
                    Tile("Always aim", "bolt", () => aimAlways, () => aimAlways = !aimAlways);
                    card = "Aim settings";
                    Slider("Aim circle", fov, 40f, 1500f, v => fov = v);
                    Slider("Snap", smooth, 0.05f, 1f, v => smooth = v);
                }
                else
                {
                    card = "Weapon mods";
                    Check("One-shot kill", () => oneShot, () => oneShot = !oneShot);
                    Check("Rapid fire", () => rapid, () => rapid = !rapid);
                    Check("No recoil or spread", () => noRecoil, () => noRecoil = !noRecoil);
                    card = "Bots";
                    Check("Freeze bots (host)", () => freeze, () => freeze = !freeze);
                    Button("Kill all enemy bots", KillBots, "Kill");
                }
                break;

            case "Visuals":
                if (!Showing) return;
                card = "See through walls";
                Tile("Player ESP", "user", () => esp, () => esp = !esp);
                Tile("Lines", "move", () => lines, () => lines = !lines);
                Tile("Chest ESP", "box", () => chestEsp, () => chestEsp = !chestEsp);
                break;

            case "Move":
                if (!Showing) return;
                if (part == 0)
                {
                    card = "Movement";
                    Tile("Fly", "move", () => fly, () => fly = !fly);
                    Tile("Noclip", "cube", () => noclip, () => noclip = !noclip);
                    Tile("No fall", "user", () => noFall, () => noFall = !noFall);
                    card = "Speeds";
                    Slider("Fly speed", flySpeed, 5f, 60f, v => flySpeed = v);
                    Slider("Run x", speed, 1f, 5f, v => speed = v);
                    Slider("Jump x", jump, 1f, 8f, v => jump = v);
                }
                else if (part == 2) FillStartCard();
                else
                {
                    card = "Teleport";
                    Button("To crosshair", TeleportToAim, "Go");
                    Button("To nearest bot", () => Nearest(BotSpots()), "Go");
                    Button("To nearest chest", () => Nearest(ChestSpots()), "Go");
                }
                break;

            case "Player":
                if (!Showing) return;
                card = "Survival";
                Tile("God mode", "bolt", () => god, () => god = !god);
                Tile("Inf. ammo", "aim", () => ammo, () => ammo = !ammo);
                Tile("Inf. builds", "box", () => builds, () => builds = !builds);
                Tile("Inf. items", "cube", () => items, () => items = !items);
                card = "Health";
                Button("Full health and shield", () =>
                {
                    var me = Fighter.Me;
                    if (!me) return;
                    Used();
                    me.Life.Told(me.Life.Most, me.Life.MostShield);
                }, "Heal");
                break;

            case "Spawn":
                if (Showing) FillSpawn(part);
                break;

            case "Sandbox":
                FillSandbox(part);
                break;

            case "Keys":
                foreach (var b in binds)
                {
                    var bind = b;
                    card = bind.Name;
                    Button("Keyboard", () => StartCapture(bind, false),
                        capture == bind && !captureIsPad ? "press..." : Short(bind.Key.Value));
                    Button("Controller", () => StartCapture(bind, true),
                        capture == bind && captureIsPad ? "press..." : Short(bind.Pad.Value));
                }
                card = "Defaults";
                Button("Reset all keys", () =>
                {
                    foreach (var b in binds) { b.Key.Value = (string)b.Key.DefaultValue; b.Pad.Value = (string)b.Pad.DefaultValue; }
                }, "Reset");
                break;

            case "Theme":
                if (part == 0) FillStyle(); else FillColour();
                break;
        }
    }

    void FillSpawn(int part)
    {
        var guns = PlayerGuns.Mine;
        var loot = LootSet.Now;
        if (!guns || !loot) return;

        if (part == 0)
        {
            card = "Rarity";
            Chips("Gun rarity", new[] { "C", "U", "R", "E", "L" }, rarity, i => rarity = i).Colors = new[]
            {
                new Color(0.7f, 0.7f, 0.7f), new Color(0.3f, 0.8f, 0.3f), new Color(0.25f, 0.55f, 1f),
                new Color(0.65f, 0.35f, 0.95f), new Color(0.95f, 0.65f, 0.15f)
            };
            int n = 0;
            foreach (var entry in loot.guns)
            {
                var gun = entry.gun;
                var want = (Rarity)rarity;
                var tier = gun.ComesIn(want) ? want : gun.Of(want).rarity;
                card = "Guns " + (1 + n++ / 6);
                Button(gun.title, () =>
                {
                    Used();
                    if (guns.Take(Loot.Of(new Item(gun, tier)))) guns.Take(Loot.Of(gun.ammo, 200));
                }, "Get");
            }
        }
        else
        {
            card = "Heals and throwables";
            foreach (var entry in loot.heals)
            {
                var heal = entry.heal;
                Button(heal.title + " x" + heal.stack, () => { Used(); guns.Take(Loot.Of(new Item(heal, heal.stack))); }, "Get");
            }
            card = "Materials";
            if (guns.Bag) Button("Max building materials", () => { Used(); FillMaterials(guns); }, "Get");
        }
    }

    void FillStyle()
    {
        card = "Window";
        Slider("Opacity", opacity.Value, 0.35f, 1f, v => opacity.Value = v);
        Slider("Size", uiScale.Value, 0.6f, 1.6f, v => uiScale.Value = v);
        Slider("Roundness", corners.Value, 0f, 1.5f, v => corners.Value = v);
        card = "Layout";
        Chips("Card columns", new[] { "2", "3" }, columns.Value == 2 ? 0 : 1, i => columns.Value = i + 2);
        Button("Centre the window", () => { posX.Value = 0.5f; posY.Value = 0.5f; }, "Centre");
        Button("Reset the theme", () =>
        {
            foreach (ConfigEntryBase e in new ConfigEntryBase[] { accentHex, tintChoice, opacity, uiScale, corners, columns, posX, posY })
                e.BoxedValue = e.DefaultValue;
        }, "Reset");
    }

    void FillColour()
    {
        card = "Accent";
        var presets = Chips("Presets", new[] { "", "", "", "", "", "" }, Array.IndexOf(AccentPresets, accentHex.Value),
            i => accentHex.Value = AccentPresets[i]);
        presets.Colors = Array.ConvertAll(AccentPresets, h => { ColorUtility.TryParseHtmlString("#" + h, out var c); return c; });
        var now = Accent;
        Slider("Red", now.r, 0f, 1f, v => accentHex.Value = ColorUtility.ToHtmlStringRGB(new Color(v, now.g, now.b)));
        Slider("Green", now.g, 0f, 1f, v => accentHex.Value = ColorUtility.ToHtmlStringRGB(new Color(now.r, v, now.b)));
        Slider("Blue", now.b, 0f, 1f, v => accentHex.Value = ColorUtility.ToHtmlStringRGB(new Color(now.r, now.g, v)));
        card = "Glass";
        var tint = Chips("Tint", new[] { "", "", "", "" }, tintChoice.Value, i => tintChoice.Value = i);
        tint.Colors = Tints;
    }

    // Rebuild the rows once per frame so every GUI pass sees the same list.
    void Build()
    {
        rows.Clear();
        if (search.Trim() == "") { Fill(tab, sub); return; }

        for (int p = 0; p < Pages.Length; p++)
            for (int s = 0; s < Pages[p].Subs.Length; s++)
                Fill(p, s);
        var wanted = search.Trim();
        rows.RemoveAll(r => (r.Label + " " + r.Card).IndexOf(wanted, StringComparison.OrdinalIgnoreCase) < 0);
    }

    void Show(int page, int part)
    {
        tab = page;
        sub = part;
        search = "";
        selected = 0;
        scrollY = 0;
        rows.Clear();
    }

    // LB/RB or PageUp/PageDown walk through every subtab in order.
    void Turn(int by)
    {
        int s = sub + by, p = tab;
        if (s >= Pages[p].Subs.Length) { p = (p + 1) % Pages.Length; s = 0; }
        if (s < 0) { p = (p + Pages.Length - 1) % Pages.Length; s = Pages[p].Subs.Length - 1; }
        Show(p, s);
    }

    void AllOff()
    {
        aimbot = aimAlways = oneShot = rapid = noRecoil = false;
        esp = lines = chestEsp = fly = noclip = noFall = false;
        god = ammo = builds = items = freeze = false;
        speed = jump = 1f;
        gravity = botDamage = stormSpeed = stormDamage = 1f;
        stormPaused = keepClear = false;
        keepAlive = 0;
    }

    // ---------------------------------------------------------------- drawing

    static readonly Dictionary<string, Texture2D> icons = new Dictionary<string, Texture2D>();
    static Texture2D shade;
    static GUIStyle text, small, centred, field;

    static Color White(float a) => new Color(1f, 1f, 1f, a);

    static float Round(float r) => r * corners.Value;

    static void Fill(Rect r, Color c, float radius) =>
        GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, radius);

    static void Edge(Rect r, Color c, float radius) =>
        GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 1f, radius);

    static void Glass(Rect r, float alpha, float radius)
    {
        Fill(r, White(alpha), Round(radius));
        Edge(r, White(alpha), Round(radius));
    }

    static void Label(Rect r, string s, GUIStyle style, float alpha = 1f)
    {
        style.normal.textColor = White(alpha);
        style.hover.textColor = White(alpha);
        GUI.Label(r, s, style);
    }

    static bool Click(Rect r) => GUI.Button(r, GUIContent.none, GUIStyle.none);

    static void Styles()
    {
        if (text != null) return;
        text = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false, padding = new RectOffset() };
        small = new GUIStyle(text) { fontSize = 11 };
        centred = new GUIStyle(text) { alignment = TextAnchor.MiddleCenter, fontSize = 12 };
        field = new GUIStyle(text) { fontSize = 13 };
        field.focused.textColor = Color.white;
        field.normal.textColor = Color.white;

        shade = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 64; y++)
        {
            float t = y / 63f;                       // 0 is the bottom
            float v = t < 0.5f ? Mathf.Lerp(0.72f, 0.82f, t * 2f) : Mathf.Lerp(0.82f, 1f, t * 2f - 1f);
            shade.SetPixel(0, y, new Color(v, v, v, 1f));
        }
        shade.Apply();
    }

    // Simple line icons on a 24 x 24 grid: each four numbers is a line, each three is a circle.
    static Texture2D Icon(string name)
    {
        if (icons.TryGetValue(name, out var t) && t) return t;
        float[] l = { }, c = { };
        switch (name)
        {
            case "aim": c = new[] { 12f, 12, 7 }; l = new[] { 12f, 1, 12, 7, 12, 17, 12, 23, 1, 12, 7, 12, 17, 12, 23, 12 }; break;
            case "eye": c = new[] { 12f, 12, 3 }; l = new[] { 2f, 12, 6, 7, 6, 7, 12, 5, 12, 5, 18, 7, 18, 7, 22, 12, 22, 12, 18, 17, 18, 17, 12, 19, 12, 19, 6, 17, 6, 17, 2, 12 }; break;
            case "move": l = new[] { 3f, 21, 21, 3, 12, 3, 21, 3, 21, 3, 21, 12 }; break;
            case "user": c = new[] { 12f, 7, 4 }; l = new[] { 4f, 21, 5, 16, 5, 16, 9, 14, 9, 14, 15, 14, 15, 14, 19, 16, 19, 16, 20, 21 }; break;
            case "box": l = new[] { 4f, 6, 20, 6, 20, 6, 20, 20, 20, 20, 4, 20, 4, 20, 4, 6, 4, 11, 20, 11, 10, 14, 14, 14 }; break;
            case "cube": l = new[] { 12f, 2, 21, 7, 21, 7, 21, 17, 21, 17, 12, 22, 12, 22, 3, 17, 3, 17, 3, 7, 3, 7, 12, 2, 3, 7, 12, 12, 12, 12, 21, 7, 12, 12, 12, 22 }; break;
            case "gear": c = new[] { 12f, 12, 3, 12, 12, 7 }; l = new[] { 12f, 2, 12, 5, 12, 19, 12, 22, 2, 12, 5, 12, 19, 12, 22, 12, 5, 5, 7, 7, 17, 17, 19, 19, 5, 19, 7, 17, 17, 7, 19, 5 }; break;
            case "palette": c = new[] { 12f, 12, 10, 8, 9, 1, 14, 7, 1, 17, 11, 1, 9, 16, 2 }; break;
            case "bolt": l = new[] { 14f, 2, 5, 13, 5, 13, 11, 13, 11, 13, 10, 22, 10, 22, 19, 10, 19, 10, 13, 10, 13, 10, 14, 2 }; break;
            case "power": c = new float[] { }; l = new[] { 12f, 2, 12, 11, 7, 5, 4, 9, 4, 9, 4, 15, 4, 15, 8, 20, 8, 20, 16, 20, 16, 20, 20, 15, 20, 15, 20, 9, 20, 9, 17, 5 }; break;
            case "search": c = new[] { 10f, 10, 7 }; l = new[] { 15f, 15, 21, 21 }; break;
        }

        const int size = 48;
        t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                var p = new Vector2((px + 0.5f) / 2f, (size - py - 0.5f) / 2f);
                float d = 100f;
                for (int i = 0; i + 3 < l.Length; i += 4)
                {
                    Vector2 a = new Vector2(l[i], l[i + 1]), ab = new Vector2(l[i + 2], l[i + 3]) - a;
                    d = Mathf.Min(d, Vector2.Distance(p, a + ab * Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude)));
                }
                for (int i = 0; i + 2 < c.Length; i += 3)
                    d = Mathf.Min(d, Mathf.Abs(Vector2.Distance(p, new Vector2(c[i], c[i + 1])) - c[i + 2]));
                t.SetPixel(px, py, White(Mathf.Clamp01((1.1f - d) * 2f)));
            }
        t.Apply();
        icons[name] = t;
        return t;
    }

    static void DrawIcon(Rect r, string name, Color c) =>
        GUI.DrawTexture(r, Icon(name), ScaleMode.ScaleToFit, true, 0f, c, 0f, 0f);

    static void Switch(Rect r, bool on)
    {
        Fill(r, on ? Accent : White(0.18f), r.height / 2f);
        float d = r.height - 4f;
        Fill(new Rect(on ? r.xMax - d - 2f : r.x + 2f, r.y + 2f, d, d), Color.white, d / 2f);
    }

    void DrawMenu()
    {
        Styles();
        float k = Scale;
        var old = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
        float sw = Screen.width / k, sh = Screen.height / k;
        var panel = new Rect(Mathf.Clamp(posX.Value * sw - Width / 2f, 0f, sw - Width),
                             Mathf.Clamp(posY.Value * sh - Height / 2f, 0f, sh - Height), Width, Height);

        GUI.BeginGroup(panel);
        var whole = new Rect(0, 0, Width, Height);
        var tint = Tints[Mathf.Clamp(tintChoice.Value, 0, Tints.Length - 1)];
        tint.a = opacity.Value;
        GUI.DrawTexture(whole, shade, ScaleMode.StretchToFill, true, 0f, tint, 0f, Round(26f));
        Edge(whole, White(0.22f), Round(26f));

        DrawSidebar();
        DrawHeader();
        DrawCards(new Rect(84, 68, Width - 98, Height - 98));
        Label(new Rect(88, Height - 27, Width - 110, 18),
            newVersion != null && InMatch ? UpdateText :
            tab == 6 && search == "" ? "Pick a key, then press the new one. Esc cancels, Backspace clears."
                                     : "F1 close    D-pad or arrows move    A / Enter select    LB RB or PgUp PgDn change page", small, 0.45f);

        // drag the window by any empty spot
        var e = Event.current;
        if (e.type == EventType.MouseDown && e.button == 0 && e.mousePosition.y < 68) { moving = "window"; grab = e.mousePosition; e.Use(); }
        GUI.EndGroup();

        if (moving != null && e.rawType == EventType.MouseUp) moving = null;
        if (moving != null && Mouse.current != null && e.type == EventType.Repaint)
        {
            var m = Mouse.current.position.ReadValue();
            var at = new Vector2(m.x, Screen.height - m.y) / k - grab;
            posX.Value = (at.x + Width / 2f) / sw;
            posY.Value = (at.y + Height / 2f) / sh;
        }
        GUI.matrix = old;
    }

    void DrawSidebar()
    {
        Glass(new Rect(10, 10, 60, Height - 20), 0.09f, 18f);
        for (int i = 0; i < Pages.Length; i++)
        {
            var r = new Rect(20, 20 + i * 48, 40, 40);
            bool here = i == tab && search == "";
            if (here) Glass(r, 0.14f, 12f);
            DrawIcon(new Rect(r.x + 10, r.y + 10, 20, 20), Pages[i].Icon, here ? Accent : White(0.85f));
            if (Click(r)) Show(i, 0);
        }
        var off = new Rect(20, Height - 62, 40, 40);
        DrawIcon(new Rect(off.x + 10, off.y + 10, 20, 20), "power", AnyOn && !sandbox.Value ? new Color(1f, 0.45f, 0.4f) : White(0.7f));
        if (Click(off)) AllOff();
        if (off.Contains(Event.current.mousePosition)) Label(new Rect(14, Height - 82, 60, 16), "All off", centred, 0.8f);
    }

    void DrawHeader()
    {
        var page = Pages[tab];
        float x = 96;
        for (int s = 0; s < page.Subs.Length; s++)
        {
            var name = search == "" ? page.Subs[s] : "Search results";
            float w = text.CalcSize(new GUIContent(name)).x + 26;
            var r = new Rect(x, 20, w, 30);
            Label(r, name, text, s == sub || search != "" ? 1f : 0.45f);
            if (s == sub && search == "") Fill(new Rect(x, 50, w - 26, 2), Accent, 1f);
            if (Click(r)) Show(tab, s);
            x += w;
            if (search != "") break;
        }

        var box = new Rect(Width - 270, 18, 196, 34);
        Glass(box, 0.08f, 17f);
        DrawIcon(new Rect(box.x + 12, box.y + 9, 16, 16), "search", White(0.6f));
        GUI.SetNextControlName("search");
        var typed = GUI.TextField(new Rect(box.x + 36, box.y + 7, box.width - 46, 20), search, 30, field);
        if (typed != search) { search = typed; scrollY = 0; selected = 0; }
        if (search == "") Label(new Rect(box.x + 36, box.y + 7, 100, 20), "Search", field, 0.4f);

        var face = new Rect(Width - 58, 16, 38, 38);
        Fill(face, Accent, 19f);
        var who = Profile.Name;
        Label(face, string.IsNullOrEmpty(who) ? "?" : who.Substring(0, 1).ToUpper(), centred);
    }

    static float HeightOf(Row r)
    {
        switch (r.Kind)
        {
            case Kind.Slider: return 36;
            case Kind.Chips: return 62;
            default: return 36;
        }
    }

    void DrawCards(Rect view)
    {
        int count = columns.Value == 2 ? 2 : 3;
        const float gap = 10;
        float width = (view.width - gap * (count - 1)) / count;
        var tops = new float[count];
        var e = Event.current;

        GUI.BeginGroup(view);
        if (rows.Count == 0)
            Label(new Rect(8, 8, view.width - 16, 60),
                search != "" ? "Nothing matches." :
                !Allowed ? "Cheats work when everyone in the lobby is in your party, or in Bots Only." :
                "Nothing here until you spawn in.", text, 0.8f);

        for (int i = 0; i < rows.Count;)
        {
            int end = i;
            while (end < rows.Count && rows[end].Card == rows[i].Card) end++;

            int col = 0;
            for (int c = 1; c < count; c++)
                if (tops[c] < tops[col] - 0.5f) col = c;

            int tiles = 0;
            float body = 0;
            for (int j = i; j < end; j++)
                if (rows[j].Kind == Kind.Tile) tiles++; else body += HeightOf(rows[j]);
            float height = 36 + (tiles + 1) / 2 * 90 + body + 6;

            var box = new Rect(col * (width + gap), tops[col] - scrollY, width, height);
            Glass(box, 0.09f, 16f);
            Label(new Rect(box.x + 14, box.y + 8, width - 28, 22), rows[i].Card, text);

            float y = box.y + 36;
            int tile = 0;
            float tileWidth = (width - 24) / 2f;
            for (int j = i; j < end; j++)
            {
                var r = rows[j];
                if (r.Kind != Kind.Tile) continue;
                r.Area = new Rect(box.x + 8 + (tile % 2) * (tileWidth + 8), y + (tile / 2) * 90, tileWidth, 82);
                DrawTile(r, j);
                tile++;
            }
            y += (tiles + 1) / 2 * 90;
            for (int j = i; j < end; j++)
            {
                var r = rows[j];
                if (r.Kind == Kind.Tile) continue;
                r.Area = new Rect(box.x + 8, y, width - 16, HeightOf(r));
                DrawRow(r, j);
                y += r.Area.height;
            }

            tops[col] += height + gap;
            i = end;
        }

        float tallest = 0;
        foreach (var t in tops) tallest = Mathf.Max(tallest, t);
        scrollMax = Mathf.Max(0, tallest - view.height);
        if (e.type == EventType.ScrollWheel) { scrollY += e.delta.y * 18f; e.Use(); }
        if (follow && e.type == EventType.Repaint && selected < rows.Count)
        {
            var a = rows[selected].Area;
            if (a.yMax > view.height) scrollY += a.yMax - view.height + 8;
            if (a.y < 0) scrollY += a.y - 40;
            follow = false;
        }
        scrollY = Mathf.Clamp(scrollY, 0, scrollMax);
        GUI.EndGroup();

        if (scrollMax > 0)
        {
            float h = view.height * view.height / (view.height + scrollMax);
            Fill(new Rect(view.xMax + 4, view.y + (view.height - h) * scrollY / scrollMax, 3, h), White(0.3f), 1.5f);
        }
    }

    void DrawTile(Row r, int i)
    {
        var a = r.Area;
        bool on = r.On();
        Glass(a, on ? 0.16f : 0.08f, 12f);
        if (i == selected) Edge(a, Accent, Round(12f));
        DrawIcon(new Rect(a.x + 10, a.y + 10, 18, 18), r.Icon, White(0.9f));
        Switch(new Rect(a.xMax - 46, a.y + 10, 36, 20), on);
        Label(new Rect(a.x + 10, a.yMax - 28, a.width - 16, 20), r.Label, text);
        if (Click(a)) { selected = i; r.Press(); }
    }

    void DrawRow(Row r, int i)
    {
        var a = r.Area;
        if (i == selected) Fill(a, White(0.09f), Round(10f));
        float mid = a.y + a.height / 2f;

        if (r.Kind == Kind.Toggle)
        {
            Label(new Rect(a.x + 6, a.y, a.width - 56, a.height), r.Label, text);
            Switch(new Rect(a.xMax - 42, mid - 10, 36, 20), r.On());
            if (Click(a)) { selected = i; r.Press(); }
        }
        else if (r.Kind == Kind.Button)
        {
            float w = Mathf.Clamp(centred.CalcSize(new GUIContent(r.Action)).x + 24, 58, 130);
            Label(new Rect(a.x + 6, a.y, a.width - w - 14, a.height), r.Label, text);
            var pill = new Rect(a.xMax - w - 6, mid - 12, w, 24);
            Glass(pill, pill.Contains(Event.current.mousePosition) ? 0.22f : 0.12f, 12f);
            Label(pill, r.Action, centred);
            if (Click(a)) { selected = i; r.Press(); }
        }
        else if (r.Kind == Kind.Slider)
        {
            float labelWidth = a.width * 0.46f;
            Label(new Rect(a.x + 6, a.y, labelWidth, a.height), r.Label + "  " + r.Value.ToString(r.Max <= 8f ? "0.0#" : "0"), small);
            var track = new Rect(a.x + labelWidth + 8, mid - 5, a.width - labelWidth - 16, 10);
            float t = Mathf.InverseLerp(r.Min, r.Max, r.Value);
            Fill(track, White(0.16f), 5f);
            Fill(new Rect(track.x, track.y, Mathf.Max(10, track.width * t), 10), Accent, 5f);
            Fill(new Rect(track.x + (track.width - 12) * t, mid - 6, 12, 12), Color.white, 6f);

            var e = Event.current;
            var id = r.Card + "/" + r.Label;
            if (e.type == EventType.MouseDown && e.button == 0 && a.Contains(e.mousePosition)) { dragging = id; selected = i; }
            if (e.rawType == EventType.MouseUp) dragging = null;
            if (dragging == id && (e.type == EventType.MouseDown || e.type == EventType.MouseDrag))
            {
                r.Set(Mathf.Lerp(r.Min, r.Max, Mathf.Clamp01((e.mousePosition.x - track.x) / track.width)));
                e.Use();
            }
        }
        else
        {
            Label(new Rect(a.x + 6, a.y + 2, a.width - 12, 18), r.Label, small, 0.7f);
            float step = Mathf.Min(40, (a.width - 8) / r.Options.Length);
            for (int o = 0; o < r.Options.Length; o++)
            {
                var dot = new Rect(a.x + 6 + o * step, a.y + 24, 28, 28);
                bool here = o == r.Index;
                var colour = r.Colors != null ? r.Colors[o] : here ? Color.white : White(0.15f);
                if (r.Colors != null) colour.a = 1f;
                Fill(dot, colour, 14f);
                if (here) Edge(new Rect(dot.x - 3, dot.y - 3, 34, 34), Color.white, 17f);
                centred.normal.textColor = centred.hover.textColor = r.Colors == null && here ? Color.black : Color.white;
                GUI.Label(dot, r.Options[o], centred);
                if (Click(dot)) { selected = i; r.Pick(o); }
            }
        }
    }
}
