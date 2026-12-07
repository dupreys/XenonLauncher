using System.IO;
using XenonLauncher.Core;
using XenonLauncher.Core.Settings;

namespace XenonLauncher.App;

/// <summary>Changing the interface language (Settings > Idioma): saves it and drops what was saved in the old language.</summary>
internal static class LanguageChoice
{
    public static string Current => Loc.Language;

    public static string NextCode => Loc.Next(Loc.Language);

    public static void Apply(string code)
    {
        App.Settings.Language = code;
        App.Store.Save(App.Settings);
        Loc.Set(code);
        SteamStore.ClearTextCaches();
        GameInfo.ClearCache();
        try
        {
            var achievements = Path.Combine(SettingsStore.DefaultDirectory, "cache", "ach");
            if (Directory.Exists(achievements)) Directory.Delete(achievements, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
