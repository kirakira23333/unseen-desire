using p5r.accessibility.Native;
using Reloaded.Hooks.Definitions;
using System.Text;
using static p5r.accessibility.Utils;

namespace p5r.accessibility.Components;

/// <summary>Read the name, button and caption shown together on the field's interaction panel.</summary>
internal unsafe class CheckPrompt
{
    private const string TaskName = "check draw";
    private const int OffKind = 0x0C, OffNameId = 0x10;
    internal const int TalkKind = 5;

    // Loaded name tables (image-relative statics), from FUN_141206780.
    private const int CheckNames = 0x2900950, DungeonCheckNames = 0x2900A08, PlaceNames = 0x29008D0,
                      NpcNames = 0x2900948, ActionNames = 0x2900938, Kind8Names = 0x29009F0;

    private const int AmbushKind = 12;
    internal static readonly Audio.OneShot? AmbushSound = Audio.OneShot.Load("ambushPrompt.wav", 0.5f, ModSound.AmbushPrompt);

    /// <summary>Navigation matches the name alone, without the button or caption.</summary>
    internal static string CurrentName { get; private set; } = "";

    internal static (int Kind, int Id) Current
    {
        get { long v = Volatile.Read(ref _current); return ((int)(v >> 32), (int)v); }
    }
    private static long _current;

    private delegate void DrawPanel(nint context, nint work);
    private delegate void DrawSprite(nint group, int id, nint position, uint color, float rotation, float scale);
    private readonly DrawPanel _drawPanel;
    private readonly DrawSprite _drawSprite;
    private readonly IHook<DrawPanel> _panel;
    private readonly IHook<DrawSprite> _sprite;
    private nint _group, _caption, _button;
    private sealed class Prompt
    {
        public nint Work, Caption, Button;
        public int Kind, Id;
    }
    private volatile Prompt? _visible;

    internal CheckPrompt(IReloadedHooks hooks)
    {
        _drawPanel = OnDraw;
        _drawSprite = OnSprite;
        _sprite = hooks.CreateHook(_drawSprite, BaseAddress + 0x1206BE0);
        _sprite.Activate();
        _panel = hooks.CreateHook(_drawPanel, BaseAddress + 0x1203310);
        _panel.Activate();
        new Thread(Poll) { IsBackground = true, Name = "P5RAccess.CheckPrompt" }.Start();
    }

    private void OnDraw(nint context, nint work)
    {
        _group = *(nint*)(work + 0x50);
        _caption = _button = 0;
        _panel.OriginalFunction(context, work);
        _group = 0;
        _visible = _caption == 0 || _button == 0 || *(int*)(work + OffKind) == 0 ? null : new Prompt
        {
            Work = work, Kind = *(int*)(work + OffKind), Id = *(int*)(work + OffNameId),
            Caption = _caption, Button = _button
        };
    }

    // Both field layouts draw the caption layers, then the button, through this helper.
    private void OnSprite(nint group, int id, nint position, uint color, float rotation, float scale)
    {
        _sprite.OriginalFunction(group, id, position, color, rotation, scale);
        if (group != _group || (color & 0xff) == 0 || scale <= 0) return;
        nint sprite = *(nint*)(group + 0x3E8);
        if (id == 8) _button = sprite;
        else _caption = sprite;
    }

    private void Poll()
    {
        (nint work, int kind, int id) last = default;
        while (true)
        {
            Thread.Sleep(60);
            try
            {
                if (!GameHasFocus() || BattleState.InBattle) continue;
                var prompt = _visible;
                if (prompt == null || prompt.Work != TaskRegistry.WorkOf(TaskRegistry.FindNode(TaskName)))
                {
                    last = default;
                    CurrentName = "";
                    Volatile.Write(ref _current, 0);
                    continue;
                }
                int kind = prompt.Kind, id = prompt.Id;
                if (last == (prompt.Work, kind, id)) continue;
                string hint = Hint(prompt.Caption, prompt.Button);
                if (hint.Length == 0) continue;
                last = (prompt.Work, kind, id);
                string name = id > 0 ? NameOf(kind, id) : "";
                CurrentName = name;
                Volatile.Write(ref _current, (long)kind << 32 | (uint)id);
                if (kind == AmbushKind) AmbushSound?.Play();
                string line = name.Length == 0 ? hint : $"{name}，{hint}";
                LogDebug($"[Check] kind {kind} id {id} = '{line}'");
                try { if (id > 0 && Describe.ObjectDescriptions.AtPrompt(kind, id) is { } look) line = $"{line}. {look}"; }
                catch (Exception lookEx) { LogError($"[Check] object look: {lookEx.GetType().Name}: {lookEx.Message}"); }
                Speech.SayEventAsync(line);
            }
            catch (Exception ex) { LogError($"[Check] {ex.GetType().Name}: {ex.Message}"); Thread.Sleep(1000); }
        }
    }

    private static string Hint(nint caption, nint button)
    {
        // P5CHECK_01 sprite 8 uses the action on the sprite itself (mapping -1).
        int action = -1;
        nint record = 0;
        byte* bytes = stackalloc byte[32];
        if (!TryReadRaw(button + 0x544, &action, 4) || action < 0 ||
            !TryReadRaw(caption + 0x30, &record, 8) || !TryReadRaw(record + 0x70, bytes, 32)) return "";
        string label = CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(bytes, 32).Split('\0')[0];
        // The resource name starts with an art-layer prefix or a date.
        label = label[(Math.Max(label.LastIndexOf('：'), label.LastIndexOf(' ')) + 1)..];
        string key = KeyBindings.PromptKey(action);
        return key.Length == 0 ? "" : $"{key} {label}";
    }

    /// <summary>The game's own kind -> table choice (FUN_1412068b0 then FUN_141206780).</summary>
    private static int TableFor(int kind)
    {
        if (kind == 8) return Kind8Names;
        return kind switch
        {
            2 or 3 or 4 => ActionNames,
            5 or 0xD or 7 or 0xE => NpcNames,
            6 => PlaceNames,
            _ => Field.TryGetCurrent(out int major, out _, out _) && Field.IsMetaverse(major) ? DungeonCheckNames : CheckNames,
        };
    }

    /// <summary>The name the game's own table gives (kind, id) — "" when there is none. Also asked by the scanner for a person it
    /// lists by the id their prompt carries (Jose: kind 5, id 291).</summary>
    internal static string NameOf(int kind, int id)
    {
        nint table = 0;
        if (!TryReadRaw(BaseAddress + TableFor(kind), &table, 8) || table == 0) return "";
        uint offset = 0;
        if (!TryReadRaw(table + 0x10 + (id & 0xFFFF) * 4, &offset, 4) || offset == 0 || offset > 0x100000) return "";
        byte* text = stackalloc byte[64];
        if (!TryReadRaw(table + (nint)offset + 4, text, 64)) return "";
        return GameText.Decode(new ReadOnlySpan<byte>(text, 64)).Trim();
    }
}
