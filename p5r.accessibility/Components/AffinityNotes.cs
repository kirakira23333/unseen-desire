using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;

namespace p5r.accessibility.Components;

internal sealed unsafe class AffinityNotes
{
    internal const string DrawSignature = "41 56 48 81 EC F0 00 00 00 8B 0D ?? ?? ?? ?? 45 33 C0 4C 8B F2 44 0F 29 94 24 80 00 00 00 41 8D 50 01";

    [Function(CallingConventions.Microsoft)]
    private delegate void Draw(nint context, nint owner);
    private readonly Draw _draw;
    private readonly IHook<Draw> _hook;

    internal AffinityNotes(IReloadedHooks hooks, nint address)
    {
        _draw = OnDraw;
        _hook = hooks.CreateHook(_draw, address);
        _hook.Activate();
    }

    private void OnDraw(nint context, nint owner)
    {
        byte* icon = (byte*)owner;
        bool playing = (icon[0x1414] & 2) != 0;
        _hook.OriginalFunction(context, owner);

        // The final draw clears the playing bit. The icon holds the on-screen note count at +0x41.
        if (playing && (icon[0x1414] & 2) == 0 && icon[0x40] == 1 && (icon[0x42] & 2) == 0)
            Speech.SayEventAsync(ModWords.Fill("affinity.notes", "Affinity notes, plus {s1}", ("s1", icon[0x41])));
    }
}
