using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// Signs RetroArch in to RetroAchievements by writing the account into its retroarch.cfg, so the achievements are earned (and shown by RetroArch)
/// while playing, without opening RetroArch's menu. The launcher asks for the password once, trades it for a token on retroachievements.org (the way
/// the emulators themselves sign in) and writes only the token: the password is never saved.
/// </summary>
public static class RetroArchAccount
{
    /// <summary>Signs in and returns the token; the message is the reason when it did not work.</summary>
    public static async Task<(bool Ok, string? Token, string Message)> LoginAsync(HttpClient http, string user, string password, CancellationToken ct = default)
    {
        try
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["r"] = "login2", ["u"] = user, ["p"] = password });
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://retroachievements.org/dorequest.php") { Content = form };
            request.Headers.UserAgent.ParseAdd("XenonLauncher");
            using var response = await http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.TryGetProperty("Success", out var success) && success.ValueKind == JsonValueKind.True
                && root.TryGetProperty("Token", out var token) && token.GetString() is { Length: > 0 } value)
                return (true, value, "Conectado.");
            var error = root.TryGetProperty("Error", out var e) ? e.GetString() : null;
            if (!string.IsNullOrWhiteSpace(error) && error.Contains("Invalid user", StringComparison.OrdinalIgnoreCase))
                return (false, null, "Usuário ou senha incorretos. É a senha da sua conta do site, não a chave da API.");
            return (false, null, string.IsNullOrWhiteSpace(error) ? "Usuário ou senha não aceitos." : error!);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (false, null, "Não consegui falar com o retroachievements.org.");
        }
    }

    /// <summary>The retroarch.cfg of an installation: beside the program (portable) when it is there, otherwise the one in AppData.</summary>
    public static string? ConfigPath(string exePath)
    {
        try
        {
            var beside = Path.Combine(Path.GetDirectoryName(exePath) ?? "", "retroarch.cfg");
            if (File.Exists(beside)) return beside;
            var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RetroArch", "retroarch.cfg");
            if (File.Exists(roaming)) return roaming;
            return File.Exists(exePath) ? beside : null; // not created yet: RetroArch reads it on the next start
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>True while RetroArch is running (it writes its settings back when it closes, which would undo the change).</summary>
    public static bool IsRunning() => System.Diagnostics.Process.GetProcessesByName("retroarch").Length > 0;

    /// <summary>Turns the achievements on with the account (token), or off (token null). Other lines of the file stay as they are.</summary>
    public static bool Apply(string exePath, string? user, string? token, out string message)
    {
        message = "";
        var path = ConfigPath(exePath);
        if (path is null) { message = "Não achei o retroarch.cfg."; return false; }
        if (IsRunning()) { message = "Feche o RetroArch e tente de novo."; return false; }
        try
        {
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            var on = token is not null;
            Set(lines, "cheevos_enable", on ? "true" : "false");
            Set(lines, "cheevos_username", on ? user ?? "" : "");
            Set(lines, "cheevos_token", on ? token! : "");
            Set(lines, "cheevos_password", ""); // the password is never kept
            var temp = path + ".xenon";
            File.WriteAllLines(temp, lines, new UTF8Encoding(false));
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = "Não consegui gravar o retroarch.cfg.";
            return false;
        }
    }

    /// <summary>True when the cfg already has the achievements on for this user.</summary>
    public static bool IsOn(string exePath, string? user)
    {
        try
        {
            var path = ConfigPath(exePath);
            if (path is null || !File.Exists(path) || string.IsNullOrEmpty(user)) return false;
            string? enable = null, name = null, token = null;
            foreach (var line in File.ReadLines(path))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim().Trim('"');
                if (key == "cheevos_enable") enable = value; else if (key == "cheevos_username") name = value; else if (key == "cheevos_token") token = value;
            }
            return enable == "true" && string.Equals(name, user, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static void Set(List<string> lines, string key, string value)
    {
        var text = $"{key} = \"{value}\"";
        for (var i = 0; i < lines.Count; i++)
        {
            var eq = lines[i].IndexOf('=');
            if (eq > 0 && lines[i][..eq].Trim() == key) { lines[i] = text; return; }
        }
        lines.Add(text);
    }
}
