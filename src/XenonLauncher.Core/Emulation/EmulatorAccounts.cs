using System.Text;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// RetroAchievements sign-in for every emulator the launcher can set up: RetroArch (retroarch.cfg) and the standalone DuckStation, PCSX2 and Dolphin
/// (their .ini files). All of them get the same token that <see cref="RetroArchAccount.LoginAsync"/> returns; the password is never written anywhere.
/// The setting names follow what each emulator writes itself when signed in by hand.
/// </summary>
public static class EmulatorAccounts
{
    private sealed record IniSpec(string Section, string Enabled, string User, string Token, string? Stamp, string EnabledOn);

    private static readonly Dictionary<string, IniSpec> Specs = new()
    {
        // DuckStation keeps the token encrypted (see DuckStationToken); it only takes the sign-in when it is portable.
        ["duckstation"] = new("Cheevos", "Enabled", "Username", "Token", "LoginTimestamp", "true"),
        ["pcsx2"] = new("Achievements", "Enabled", "Username", "Token", "LoginTimestamp", "true"),
        ["dolphin"] = new("Achievements", "Enabled", "Username", "ApiToken", null, "True"),
    };

    /// <summary>The emulators registered by the person that can be signed in (RetroArch and the known standalone ones with an INI).</summary>
    public static List<EmulatorEntry> Supported(IEnumerable<EmulatorEntry> all) =>
        all.Where(e => File.Exists(e.ExePath) && (e.Kind == "RetroArch" || (e.Kind == "Standalone" && Specs.ContainsKey(Id(e) ?? "")))).ToList();

    internal static string? Id(EmulatorEntry e) => (Standalone.Identify(e.ExePath)?.Id ?? e.Profile)?.ToLowerInvariant();

    public static string DisplayName(EmulatorEntry e) => e.Kind == "RetroArch" ? "RetroArch" : Standalone.ById(Id(e))?.Name ?? e.Name;

    public static bool IsRunning(EmulatorEntry e)
    {
        if (e.Kind == "RetroArch") return RetroArchAccount.IsRunning();
        var prefix = Id(e) ?? "";
        try { return System.Diagnostics.Process.GetProcesses().Any(p => p.ProcessName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)); }
        catch (InvalidOperationException) { return false; }
    }

    public static bool IsOn(EmulatorEntry e, string? user)
    {
        if (e.Kind == "RetroArch") return RetroArchAccount.IsOn(e.ExePath, user);
        try
        {
            if (Id(e) is not { } id || !Specs.TryGetValue(id, out var spec) || string.IsNullOrEmpty(user)) return false;
            return LoginPaths(id, e.ExePath).Where(File.Exists).Select(File.ReadAllLines).Any(lines =>
                string.Equals(Get(lines, spec.Section, spec.Enabled), spec.EnabledOn, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Get(lines, spec.Section, spec.User), user, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(Get(lines, spec.Section, spec.Token)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The login token of a emulator already signed in as this user (RetroArch, PCSX2 or Dolphin keep it as it is), so the others can be turned on without the password.</summary>
    public static string? FindToken(IEnumerable<EmulatorEntry> all, string user)
    {
        try
        {
            foreach (var e in all.Where(e => File.Exists(e.ExePath)))
            {
                if (e.Kind == "RetroArch")
                {
                    var path = RetroArchAccount.ConfigPath(e.ExePath);
                    if (path is null || !File.Exists(path)) continue;
                    string? name = null, token = null;
                    foreach (var line in File.ReadLines(path))
                    {
                        var eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        var key = line[..eq].Trim();
                        var value = line[(eq + 1)..].Trim().Trim('"');
                        if (key == "cheevos_username") name = value; else if (key == "cheevos_token") token = value;
                    }
                    if (string.Equals(name, user, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(token)) return token;
                }
                else if (e.Kind == "Standalone" && Id(e) is { } id && id != "duckstation" && Specs.TryGetValue(id, out var spec))
                {
                    foreach (var path in LoginPaths(id, e.ExePath).Where(File.Exists))
                    {
                        var lines = File.ReadAllLines(path);
                        if (string.Equals(Get(lines, spec.Section, spec.User), user, StringComparison.OrdinalIgnoreCase) && Get(lines, spec.Section, spec.Token) is { Length: > 0 } token) return token;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Signs the emulator in (token given) or out (token null).</summary>
    public static bool Apply(EmulatorEntry e, string? user, string? token, out string message)
    {
        if (e.Kind == "RetroArch") return RetroArchAccount.Apply(e.ExePath, user, token, out message);
        message = "";
        if (Id(e) is not { } id || !Specs.TryGetValue(id, out var spec)) { message = "Emulador não suportado."; return false; }
        if (IsRunning(e)) { message = "Feche o " + DisplayName(e) + " e tente de novo."; return false; }
        var paths = LoginPaths(id, e.ExePath);
        if (id == "duckstation" && token is not null && paths.Count == 0 && IniPaths(id, e.ExePath).Count > 0)
        { message = "O DuckStation precisa estar em modo portátil (um arquivo portable.txt na pasta dele) para o login automático; sem isso, entre pelo próprio DuckStation."; return false; }
        if (paths.Count == 0) { message = "Abra o " + DisplayName(e) + " uma vez para ele criar as configurações, e tente de novo."; return false; }
        try
        {
            // every settings file found is written (a portable install and the one in Documents can both exist): the emulator reads whichever it uses
            foreach (var path in paths)
            {
                var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
                var on = token is not null;
                Set(lines, spec.Section, spec.Enabled, on ? spec.EnabledOn : spec.EnabledOn == "True" ? "False" : "false");
                Set(lines, spec.Section, spec.User, on ? user ?? "" : "");
                Set(lines, spec.Section, spec.Token, on ? (id == "duckstation" ? DuckStationToken(user ?? "", token!) : token!) : "");
                if (spec.Stamp is not null) Set(lines, spec.Section, spec.Stamp, on ? DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString() : "0");
                var temp = path + ".xenon";
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                File.Move(temp, path, true);
            }
            message = string.Join(" | ", paths);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = "Não consegui gravar as configurações do " + DisplayName(e) + ".";
            return false;
        }
    }

    /// <summary>
    /// DuckStation does not keep the login token as it is: it stores it encrypted, AES-128-CBC with zero padding, in base64. The key comes from the user name
    /// (SHA-256, then 100 more rounds of SHA-256): the first 16 bytes are the key and the last 16 the start vector. This is the form of a portable
    /// DuckStation (one with a portable.txt beside it); outside of portable mode the key also takes an identifier of the machine, which is not reproduced here.
    /// </summary>
    internal static string DuckStationToken(string user, string token)
    {
        var key = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(user));
        for (var i = 0; i < 100; i++) key = System.Security.Cryptography.SHA256.HashData(key);
        var data = new byte[Math.Max(1, (Encoding.UTF8.GetByteCount(token) + 15) / 16) * 16];
        Encoding.UTF8.GetBytes(token, 0, token.Length, data, 0);
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key[..16];
        var encrypted = aes.EncryptCbc(data, key[16..], System.Security.Cryptography.PaddingMode.None);
        return Convert.ToBase64String(encrypted);
    }

    /// <summary>The files that take the sign-in: the settings file, except where the emulator keeps the sign-in in a file of its own (Dolphin) or only a portable DuckStation accepts it.</summary>
    internal static List<string> LoginPaths(string id, string exe)
    {
        var files = IniPaths(id, exe);
        try
        {
            if (id == "duckstation")
            {
                var dir = Path.GetDirectoryName(exe) ?? "";
                // a DuckStation with its settings.ini beside the program is a portable one (that is the file it reads)
                return files.Where(f => string.Equals(Path.GetDirectoryName(f), dir, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            if (id == "dolphin") return files.Select(f => Path.Combine(Path.GetDirectoryName(f) ?? "", "RetroAchievements.ini")).ToList();
        }
        catch (ArgumentException) { }
        return files;
    }

    /// <summary>The settings file: the one beside the program when the emulator is portable, otherwise the one in the user's folders.</summary>
    internal static List<string> IniPaths(string id, string exe)
    {
        try
        {
            var dir = Path.GetDirectoryName(exe) ?? "";
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var candidates = id switch
            {
                "duckstation" => new[] { Path.Combine(dir, "settings.ini"), Path.Combine(docs, "DuckStation", "settings.ini"), Path.Combine(roaming, "DuckStation", "settings.ini") },
                "pcsx2" => new[] { Path.Combine(dir, "inis", "PCSX2.ini"), Path.Combine(docs, "PCSX2", "inis", "PCSX2.ini") },
                "dolphin" => new[] { Path.Combine(dir, "User", "Config", "Dolphin.ini"), Path.Combine(roaming, "Dolphin Emulator", "Config", "Dolphin.ini"), Path.Combine(docs, "Dolphin Emulator", "Config", "Dolphin.ini") },
                _ => Array.Empty<string>(),
            };
            // a portable install (a portable.txt / portable.ini beside the program, or Dolphin's User folder) has its own file: it comes first, as listed
            return candidates.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (ArgumentException) { return new List<string>(); }
    }

    internal static string? Get(IEnumerable<string> lines, string section, string key)
    {
        var inside = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { inside = string.Equals(line[1..^1], section, StringComparison.OrdinalIgnoreCase); continue; }
            if (!inside) continue;
            var eq = line.IndexOf('=');
            if (eq > 0 && string.Equals(line[..eq].Trim(), key, StringComparison.OrdinalIgnoreCase)) return line[(eq + 1)..].Trim();
        }
        return null;
    }

    /// <summary>Sets "key = value" inside [section] (created when missing); every other line stays as it is.</summary>
    internal static void Set(List<string> lines, string section, string key, string value)
    {
        var start = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('[') && line.EndsWith(']') && string.Equals(line[1..^1], section, StringComparison.OrdinalIgnoreCase)) { start = i; break; }
        }
        if (start < 0)
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add($"{key} = {value}");
            return;
        }
        var end = start + 1;
        while (end < lines.Count && !(lines[end].TrimStart().StartsWith('[') && lines[end].TrimEnd().EndsWith(']')))
        {
            var eq = lines[end].IndexOf('=');
            if (eq > 0 && string.Equals(lines[end][..eq].Trim(), key, StringComparison.OrdinalIgnoreCase)) { lines[end] = $"{key} = {value}"; return; }
            end++;
        }
        var at = end;
        while (at > start + 1 && lines[at - 1].Trim().Length == 0) at--; // before the blank lines that close the section
        lines.Insert(at, $"{key} = {value}");
    }
}
