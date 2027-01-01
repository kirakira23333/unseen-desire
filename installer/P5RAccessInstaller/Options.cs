namespace P5RAccessInstaller;

/// <param name="Source">The latest GitHub release. Use --source to test a staging directory or server.</param>
/// <param name="GameExe"><c>--game &lt;path to P5R.exe&gt;</c>: skip the Steam search.</param>
/// <param name="TestDir"><c>--test &lt;folder&gt;</c>: a TEST install — Reloaded II's settings file kept in that folder instead of
/// the PC's (%AppData%), so the PC's own Reloaded is never read or written; the default folders inside it; no shortcuts. For
/// hearing the window as a new player would (Haru's ear test, 2026-10-29); the game cannot be started from such an install.</param>
public record Options(string Source, string? GameExe, string? TestDir)
{
    public bool Test => TestDir != null;

    public static Options Parse(string[] args)
    {
        string? source = null, game = null, test = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--source" && i + 1 < args.Length) source = args[++i];
            else if (args[i] == "--game" && i + 1 < args.Length) game = args[++i];
            else if (args[i] == "--test" && i + 1 < args.Length) test = args[++i];
        }
        // a TEST KIT (test-mode.txt beside the exe) is always a test install, whichever way it is opened: Haru's first ear test
        // opened the exe itself, not the test shortcut, and installed into the real Reloaded (2026-10-29)
        if (test == null && File.Exists(Path.Combine(AppContext.BaseDirectory, "test-mode.txt")))
            test = Path.Combine(AppContext.BaseDirectory, "test install");
        return new Options(source ?? p5r.accessibility.ReleaseFeed.Latest, game, test);
    }
}
