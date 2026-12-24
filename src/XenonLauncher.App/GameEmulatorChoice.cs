using XenonLauncher.Core;
using XenonLauncher.Core.Emulation;

namespace XenonLauncher.App;

/// <summary>The emulator (and core) of ONE emulated game: "Automático" follows the platform's choice, the others open this game with that emulator.</summary>
internal static class GameEmulatorChoice
{
    public static bool Applies(Game game) => game.Source == EmulatorProvider.ProviderName && Platforms.Find(game.Platform) is not null;

    private static List<(string Label, string Value)> Options(Game game)
    {
        var list = new List<(string Label, string Value)> { ("Automático", "") };
        if (Platforms.Find(game.Platform) is { } platform) list.AddRange(EmulatorProvider.Choices(platform, App.Settings.Emulators));
        return list;
    }

    public static string CurrentLabel(Game game)
    {
        var value = App.Settings.GameEmulators.GetValueOrDefault(game.Id) ?? "";
        var found = Options(game).FirstOrDefault(o => o.Value == value);
        return found.Label ?? "Automático";
    }

    /// <summary>Steps to the next choice (and back to automatic after the last), saves it and returns its label.</summary>
    public static string Next(Game game)
    {
        var options = Options(game);
        var value = App.Settings.GameEmulators.GetValueOrDefault(game.Id) ?? "";
        var at = options.FindIndex(o => o.Value == value);
        var next = options[(at + 1) % options.Count];
        if (next.Value.Length == 0) App.Settings.GameEmulators.Remove(game.Id); else App.Settings.GameEmulators[game.Id] = next.Value;
        App.Store.Save(App.Settings);
        return next.Label;
    }
}
