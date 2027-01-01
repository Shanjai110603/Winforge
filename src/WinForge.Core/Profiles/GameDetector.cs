namespace WinForge.Core.Profiles;

/// <summary>Tells games from other programs by where they are installed.</summary>
public static class GameDetector
{
    private static readonly string[] s_gameFolders =
    {
        @"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\XboxGames\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\Ubisoft Game Launcher\games\", @"\EA Games\"
    };

    // Launchers, crash reporters and helpers live in the same folders.
    private static readonly string[] s_notGames = { @"\Epic Games\Launcher\", @"\Riot Client\", "CrashHandler", "CrashReport", "CrashPad", "EasyAntiCheat", "BEService", "EOSOverlay", "UnityCrash" };

    public static bool IsGame(string? programPath) =>
        programPath != null
        && s_gameFolders.Any(f => programPath.Contains(f, StringComparison.OrdinalIgnoreCase))
        && !s_notGames.Any(n => programPath.Contains(n, StringComparison.OrdinalIgnoreCase));
}
