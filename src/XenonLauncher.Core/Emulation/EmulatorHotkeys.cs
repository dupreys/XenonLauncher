using System.Text;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// Controller shortcuts of an emulator that would answer the launcher's own: Select + Start opens the launcher's game menu, and PCSX2 has "Desligar a Máquina Virtual"
/// (Shut Down Virtual Machine) on that same pair of buttons by default, so it closed the game as soon as the menu opened. Before a PCSX2 game starts, that one
/// shortcut is taken out of its settings (the other shortcuts are left alone).
/// </summary>
public static class EmulatorHotkeys
{
    public static void FreeLauncherCombo(string exePath)
    {
        try
        {
            if (!string.Equals(Standalone.Identify(exePath)?.Id, "pcsx2", StringComparison.OrdinalIgnoreCase)) return;
            if (System.Diagnostics.Process.GetProcesses().Any(p => p.ProcessName.StartsWith("pcsx2", StringComparison.OrdinalIgnoreCase))) return; // it would write its own back on closing
            foreach (var path in EmulatorAccounts.IniPaths("pcsx2", exePath))
            {
                var lines = File.ReadAllLines(path).ToList();
                var inside = false;
                var changed = false;
                for (var i = 0; i < lines.Count; i++)
                {
                    var line = lines[i].Trim();
                    if (line.StartsWith('[') && line.EndsWith(']')) { inside = string.Equals(line[1..^1], "Hotkeys", StringComparison.OrdinalIgnoreCase); continue; }
                    if (!inside) continue;
                    var eq = line.IndexOf('=');
                    if (eq <= 0 || !string.Equals(line[..eq].Trim(), "ShutdownVM", StringComparison.OrdinalIgnoreCase)) continue;
                    var value = line[(eq + 1)..];
                    // only the pair that the launcher uses (Select/Back + Start), alone or with other buttons
                    if (value.Contains("Back", StringComparison.OrdinalIgnoreCase) && value.Contains("Start", StringComparison.OrdinalIgnoreCase))
                    {
                        lines.RemoveAt(i--);
                        changed = true;
                    }
                }
                if (!changed) continue;
                var temp = path + ".xenon";
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                File.Move(temp, path, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }
}
