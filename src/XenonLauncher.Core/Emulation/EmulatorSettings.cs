namespace XenonLauncher.Core.Emulation;

/// <summary>An emulator the user registered by choosing its program (RetroArch now; ES-DE and standalone ones later).</summary>
public sealed class EmulatorEntry
{
    public string Id { get; set; } = "";

    /// <summary>"RetroArch", "ESDE", "Standalone" (a known one: Dolphin, PCSX2, Cemu...; see <see cref="Profile"/>) or "Custom" (any program, told how to open a ROM by <see cref="Args"/>).</summary>
    public string Kind { get; set; } = "RetroArch";

    public string Name { get; set; } = "";

    /// <summary>The emulator's program (retroarch.exe).</summary>
    public string ExePath { get; set; } = "";

    /// <summary>Standalone: the id of the known emulator ("dolphin"...).</summary>
    public string? Profile { get; set; }

    /// <summary>Standalone and Custom: how the program is told to open a ROM, with {rom} in its place. Null: the default of the known emulator.</summary>
    public string? Args { get; set; }
}

/// <summary>The folder with the ROMs of ONE platform, and what opens them. A folder holds one platform only.</summary>
public sealed class RomFolder
{
    public string Id { get; set; } = "";

    /// <summary>The platform key ("snes", "ps1"...), see <see cref="Platforms"/>.</summary>
    public string Platform { get; set; } = "";

    public string Folder { get; set; } = "";

    /// <summary>The <see cref="EmulatorEntry.Id"/> that opens these games (null: the first emulator that can).</summary>
    public string? EmulatorId { get; set; }

    /// <summary>RetroArch: the core to use ("snes9x"), null for the best one found in its cores folder.</summary>
    public string? Core { get; set; }
}
