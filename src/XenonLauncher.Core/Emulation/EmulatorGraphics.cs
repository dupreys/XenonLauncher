using System.Text;

namespace XenonLauncher.Core.Emulation;

/// <summary>One picture setting of an emulator: its name, what it does and the values it can take (label for the person, value for the file).</summary>
public sealed record GfxOption(string Title, string Hint, string[] Labels, string[] Values, string Section, string Key, string File = "main");

/// <summary>
/// Picture settings (resolution, texture filtering, aspect ratio, vsync) of the emulators, read from and written to each emulator's own configuration, so
/// the person changes them from the launcher with the controller. DuckStation, PCSX2 and Dolphin have them in their .ini files; RetroArch's resolution
/// belongs to each core, so only its global picture settings are here. Nothing is written while the emulator is open (it would be overwritten on closing).
/// The setting names follow what each emulator writes itself; a value an emulator does not know goes back to its default.
/// </summary>
public static class EmulatorGraphics
{
    private static readonly string[] Scales = { "1", "2", "3", "4", "5", "6", "8" };
    private static readonly string[] ScaleLabels = { "1× nativa", "2×", "3×", "4×", "5×", "6×", "8×" };
    private static readonly string[] OnOff = { "true", "false" };
    private static readonly string[] OnOffLabels = { "Ligado", "Desligado" };

    public static bool Supports(EmulatorEntry e) => Options(e).Count > 0;

    public static List<GfxOption> Options(EmulatorEntry e)
    {
        if (e.Kind == "RetroArch")
            return new()
            {
                new("Suavizar a imagem", "Filtro bilinear: suaviza os pixels. Desligado deixa a imagem nítida, com os pixels aparentes.", OnOffLabels, OnOff, "", "video_smooth"),
                new("Escala inteira", "Só aumenta a imagem em múltiplos exatos (2×, 3×…): pixels perfeitos, com faixas pretas nas bordas.", OnOffLabels, OnOff, "", "video_scale_integer"),
                new("Sincronização vertical", "Evita rasgos na imagem. Pode aumentar um pouco o atraso do controle.", OnOffLabels, OnOff, "", "video_vsync"),
                new("Tela cheia", "Abre o RetroArch em tela cheia.", OnOffLabels, OnOff, "", "video_fullscreen"),
            };
        if (e.Kind != "Standalone") return new();
        return EmulatorAccounts.Id(e) switch
        {
            "duckstation" => new()
            {
                new("Resolução interna", "Quantas vezes a resolução original do PlayStation. Mais alto fica mais nítido e pesa mais na placa de vídeo.", ScaleLabels, Scales, "GPU", "ResolutionScale"),
                new("Filtragem de texturas", "Como as texturas são suavizadas. Nearest mantém o visual original.", new[] { "Nearest", "Bilinear", "Bilinear (sem bordas)", "JINC2", "xBR" }, new[] { "Nearest", "Bilinear", "BilinearBinAlpha", "JINC2", "xBR" }, "GPU", "TextureFilter"),
                new("Proporção de tela", "O formato da imagem na tela.", new[] { "Automática (nativa do jogo)", "4:3", "16:9", "Pixel quadrado 1:1" }, new[] { "Auto (Game Native)", "4:3", "16:9", "PAR 1:1" }, "Display", "AspectRatio"),
                new("Sincronização vertical", "Evita rasgos na imagem. Pode aumentar um pouco o atraso do controle.", OnOffLabels, OnOff, "Display", "VSync"),
            },
            "pcsx2" => new()
            {
                new("Resolução interna", "Quantas vezes a resolução original do PlayStation 2. Mais alto fica mais nítido e pesa mais na placa de vídeo.", ScaleLabels, Scales, "EmuCore/GS", "upscale_multiplier"),
                new("Filtragem de texturas", "Como as texturas são suavizadas.", new[] { "Nearest", "Bilinear (padrão do PS2)", "Bilinear (sempre)" }, new[] { "0", "2", "3" }, "EmuCore/GS", "filter"),
                new("Proporção de tela", "O formato da imagem na tela.", new[] { "Esticar", "Automática 4:3/3:2", "4:3", "16:9" }, new[] { "Stretch", "Auto 4:3/3:2", "4:3", "16:9" }, "EmuCore/GS", "AspectRatio"),
                new("Sincronização vertical", "Evita rasgos na imagem. Pode aumentar um pouco o atraso do controle.", new[] { "Ligado", "Desligado" }, new[] { "1", "0" }, "EmuCore/GS", "VsyncEnable"),
            },
            "dolphin" => new()
            {
                new("Resolução interna", "Quantas vezes a resolução original do GameCube e do Wii. Mais alto fica mais nítido e pesa mais.", new[] { "Automática", "1× nativa", "2× (720p)", "3× (1080p)", "4× (1440p)", "5×", "6× (4K)" }, new[] { "0", "1", "2", "3", "4", "5", "6" }, "Settings", "InternalResolution", "gfx"),
                new("Filtragem anisotrópica", "Deixa as texturas inclinadas mais nítidas.", new[] { "1×", "2×", "4×", "8×", "16×" }, new[] { "0", "1", "2", "3", "4" }, "Enhancements", "MaxAnisotropy", "gfx"),
                new("Proporção de tela", "O formato da imagem na tela.", new[] { "Automática", "Forçar 16:9", "Forçar 4:3", "Esticar" }, new[] { "0", "1", "2", "3" }, "Settings", "AspectRatio", "gfx"),
                new("Sincronização vertical", "Evita rasgos na imagem. Pode aumentar um pouco o atraso do controle.", new[] { "Ligado", "Desligado" }, new[] { "True", "False" }, "Hardware", "VSync", "gfx"),
            },
            _ => new(),
        };
    }

    /// <summary>The file(s) of an option: the emulator's own, or Dolphin's GFX.ini beside its Dolphin.ini.</summary>
    private static List<string> Files(EmulatorEntry e, GfxOption o)
    {
        if (e.Kind == "RetroArch") return RetroArchAccount.ConfigPath(e.ExePath) is { } c ? new() { c } : new();
        var id = EmulatorAccounts.Id(e) ?? "";
        var files = EmulatorAccounts.IniPaths(id, e.ExePath);
        if (o.File == "gfx") files = files.Select(f => Path.Combine(Path.GetDirectoryName(f) ?? "", "GFX.ini")).Where(File.Exists).ToList();
        return files;
    }

    /// <summary>The current value of the option, null when the emulator has not written it yet (its default is in use).</summary>
    public static string? Read(EmulatorEntry e, GfxOption o)
    {
        try
        {
            var file = Files(e, o).FirstOrDefault();
            if (file is null) return null;
            var lines = File.ReadAllLines(file);
            if (e.Kind == "RetroArch")
            {
                foreach (var line in lines)
                {
                    var eq = line.IndexOf('=');
                    if (eq > 0 && line[..eq].Trim() == o.Key) return line[(eq + 1)..].Trim().Trim('"');
                }
                return null;
            }
            return EmulatorAccounts.Get(lines, o.Section, o.Key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The label shown for the current value (the first label when nothing is written, which is the emulator's usual).</summary>
    public static string Current(EmulatorEntry e, GfxOption o)
    {
        var value = Read(e, o);
        var at = value is null ? -1 : Array.FindIndex(o.Values, v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
        return at >= 0 ? o.Labels[at] : value is null ? "Padrão do emulador" : value;
    }

    /// <summary>Steps the option to its next value and saves it in the emulator's configuration.</summary>
    public static bool Next(EmulatorEntry e, GfxOption o, out string message)
    {
        message = "";
        if (EmulatorAccounts.IsRunning(e)) { message = "Feche o " + EmulatorAccounts.DisplayName(e) + " e tente de novo."; return false; }
        var files = Files(e, o);
        if (files.Count == 0) { message = "Abra o " + EmulatorAccounts.DisplayName(e) + " uma vez para ele criar as configurações, e tente de novo."; return false; }
        var value = Read(e, o);
        var at = value is null ? -1 : Array.FindIndex(o.Values, v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
        var next = o.Values[(at + 1) % o.Values.Length];
        try
        {
            foreach (var file in files)
            {
                var lines = File.ReadAllLines(file).ToList();
                if (e.Kind == "RetroArch") RetroArchAccount.Set(lines, o.Key, next);
                else EmulatorAccounts.Set(lines, o.Section, o.Key, next);
                var temp = file + ".xenon";
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                File.Move(temp, file, true);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = "Não consegui gravar as configurações do " + EmulatorAccounts.DisplayName(e) + ".";
            return false;
        }
    }
}
