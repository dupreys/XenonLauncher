using XenonLauncher.Core;
using XenonLauncher.Core.Emulation;

namespace XenonLauncher.App;

/// <summary>Widescreen and 60 FPS of one PS2 game (PCSX2), shown in the game's options when the game has those patches.</summary>
internal static class Ps2GameChoice
{
    public static Ps2Patches.Info? Info(Game game) =>
        game.Source == EmulatorProvider.ProviderName && game.Platform == "ps2" ? Ps2Patches.Find(game.RomPath, game.ExecutablePath) : null;

    /// <summary>Downloads PCSX2's patches.zip when it is missing or old; true when the options should be drawn again.</summary>
    public static async Task<bool> EnsurePatchesAsync(Game game)
    {
        if (game.Source != EmulatorProvider.ProviderName || game.Platform != "ps2") return false;
        return await Ps2Patches.EnsureZipAsync(game.ExecutablePath, LibraryService.Web, CancellationToken.None);
    }

    public static string Label(Ps2Patches.Info info, bool widescreen)
    {
        var name = widescreen ? info.Widescreen : info.Fps;
        var title = widescreen ? "Widescreen 16:9" : "60 FPS";
        if (name is null) return AppTexts.T(title) + ": " + AppTexts.T("indisponível");
        return AppTexts.T(title) + ": " + AppTexts.T(Ps2Patches.IsOn(info, name, widescreen) ? "ligado" : "desligado");
    }

    /// <summary>Flips it; returns the message to show.</summary>
    public static string Toggle(Ps2Patches.Info info, bool widescreen)
    {
        var name = widescreen ? info.Widescreen : info.Fps;
        if (name is null) return AppTexts.T("Este jogo não tem esse patch no PCSX2.");
        return Ps2Patches.Toggle(info, name, widescreen) is null
            ? AppTexts.T("Feche o PCSX2 antes de mudar isso.")
            : Label(info, widescreen);
    }
}
