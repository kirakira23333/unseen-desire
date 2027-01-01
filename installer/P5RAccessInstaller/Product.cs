namespace P5RAccessInstaller;

/// <summary>Everything that names the mod, the game and where releases live — one place, so a rename is one edit.</summary>
public static class Product
{
    /// <summary>The name players see and hear (Haru, 2026-10-29: "Unseen Desire"; it was P5R Access).</summary>
    public const string Name = "Unseen Desire";
    public const string ModId = "p5r.accessibility";          // the mod's folder and Reloaded id: never renamed
    public const string AppId = "p5r.exe";                    // Reloaded's app id for Persona 5 Royal
    public const string AppName = "Persona 5 Royal";
    public const string GameExe = "P5R.exe";
    public const string SteamFolder = "P5R";                  // steamapps\common\P5R
    public const string Package = "Unseen-Desire-Mod.zip";
    /// <summary>The game shortcut (Haru, 2026-10-29: "Persona 5 Royal: Unseen Desire" — a colon cannot be in a Windows file name, so
    /// the file says a dash and the shortcut's description the colon).</summary>
    public const string ShortcutName = "Persona 5 Royal - Unseen Desire";
    public const string ShortcutTitle = "Persona 5 Royal: Unseen Desire";
}
