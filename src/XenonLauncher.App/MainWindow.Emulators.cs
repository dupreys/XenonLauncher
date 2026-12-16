using System.IO;
using System.Windows;
using System.Windows.Threading;
using XenonLauncher.Core;
using XenonLauncher.Core.Emulation;

namespace XenonLauncher.App;

// Settings > Emuladores: the emulators the person registered (RetroArch for now) and the ROM folder of each platform. The games of those folders
// are listed by EmulatorProvider and shown in the Emulados tab.
public partial class MainWindow
{
    private string? _emuView; // null: the list; "emu:<id>": one emulator; "plat:<key>": one platform

    private bool EmuTabVisible() => Cfg.Emulators.Count > 0 || _all.Any(c => c.Game.Source == EmulatorProvider.ProviderName);

    private string? _emuFolder; // Emulados tab: the platform whose games are open (null: the list of consoles)

    /// <summary>The tile of a console folder: not a game, a card with the picture of the console and how many games it holds.</summary>
    internal static GameCard EmulatorFolderCard(string platform, Game sample, int count)
    {
        var icon = ConsoleIcons.PathFor(platform, sample.PlatformShort ?? "");
        var text = count == 1 ? "1 jogo" : $"{count} jogos";
        return new GameCard(new Game("EmulatorFolder", platform + "#" + count, sample.PlatformName ?? platform)
        {
            Platform = platform,
            PlatformName = sample.PlatformName,
            PlatformShort = sample.PlatformShort,
            EmulatorName = text,
            CoverPath = icon,
        });
    }

    private void OpenEmulatorFolder(string platform)
    {
        Sfx.Play("open");
        _emuFolder = platform;
        ApplyLibraryView();
        FocusGridWhere(_ => true);
    }

    private void CloseEmulatorFolder()
    {
        var was = _emuFolder;
        _emuFolder = null;
        ApplyLibraryView();
        FocusGridWhere(c => c.Game.Platform == was); // back on the console folder we came from
    }

    private void FocusGridWhere(Func<GameCard, bool> pick)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var card = _gridItems.FirstOrDefault(pick) ?? _gridItems.FirstOrDefault();
            if (card is not null && LibraryGrid.ItemContainerGenerator.ContainerFromItem(card) is DependencyObject box && FirstButton(box) is { } b) b.Focus();
        }), DispatcherPriority.Loaded);
    }

    private DispatcherTimer? _emuRefresh;

    /// <summary>The games are read again a moment after the last change (the person may be stepping through the cores).</summary>
    private void RefreshEmulatorGamesSoon()
    {
        _emuRefresh ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _emuRefresh.Tick -= OnEmuRefreshTick;
        _emuRefresh.Tick += OnEmuRefreshTick;
        _emuRefresh.Stop();
        _emuRefresh.Start();
    }

    private void OnEmuRefreshTick(object? sender, EventArgs e)
    {
        _emuRefresh?.Stop();
        _ = RefreshAsync();
    }

    private void BuildEmulators()
    {
        if (_emuView is { } view && view.StartsWith("emu:", StringComparison.Ordinal) && Cfg.Emulators.FirstOrDefault(x => x.Id == view[4..]) is { } emulator) { BuildEmulator(emulator); return; }
        if (_emuView is { } view3 && view3.StartsWith("esde:", StringComparison.Ordinal) && Cfg.Emulators.FirstOrDefault(x => x.Id == view3[5..]) is { } esde) { BuildEsdeSystems(esde); return; }
        if (_emuView is { } view2 && view2.StartsWith("plat:", StringComparison.Ordinal) && Platforms.Find(view2[5..]) is { } platform) { BuildPlatform(platform); return; }
        if (_emuView == "plats") { BuildPlatformList(); return; }
        _emuView = null;

        AddRow("Adicionar um emulador", "Escolha o retroarch.exe (os núcleos vêm da pasta \"cores\"), o ES-DE.exe (as plataformas e os emuladores vêm dele), um emulador conhecido (Dolphin, PCSX2, Cemu, DuckStation, PPSSPP, melonDS, mGBA) ou qualquer outro programa, como emulador personalizado.", Glyph(""), () =>
            OpenPicker("exe", "Escolher o emulador", null, path => AddEmulator(path)));
        Toggle("Informações dos jogos (LaunchBox)", "Baixa uma vez a base de dados do LaunchBox (cerca de 100 MB) e mostra descrição, data, produtora, gêneros e imagens dos jogos emulados. Os textos vêm em inglês.",
            () => Cfg.LaunchBoxMetadata, v => Cfg.LaunchBoxMetadata = v, () => { if (Cfg.LaunchBoxMetadata) RefreshEmulatorGamesSoon(); });
        if (Cfg.LaunchBoxMetadata)
            AddRow("Estado das informações", "Aperte para procurar de novo as informações dos jogos emulados.",
                Text(LaunchBox.Busy && LaunchBox.Status.Length > 0 ? AppTexts.T(LaunchBox.Status) : string.Format(AppTexts.T("{0} jogos"), LaunchBox.KnownCount)),
                () => { LaunchBox.Request(_all.Where(c => c.Game.Source == EmulatorProvider.ProviderName).Select(c => c.Game), force: true); Say("Procurando as informações dos jogos emulados…"); Rebuild(_rowIndex); });
        foreach (var e in Cfg.Emulators)
        {
            var exists = File.Exists(e.ExePath);
            var extra = "";
            if (exists && e.Kind == "Custom") extra = "  ·  " + AppTexts.T("Personalizado");
            else if (exists && e.Kind == "Standalone" && Standalone.ById(e.Profile) is { } sd) extra = "  ·  " + string.Join(", ", sd.Platforms.Select(k => Platforms.Find(k)?.Short ?? k));
            else if (exists && e.Kind == "RetroArch") extra = $"  ·  {RetroArch.InstalledCores(e.ExePath).Count} " + AppTexts.T("núcleos");
            else if (exists && EmulatorProvider.EsdeSystems.TryGetValue(e.Id, out var seen)) extra = $"  ·  {seen.Count} " + AppTexts.T("plataformas");
            AddRow(e.Name, e.ExePath + extra, Text(exists ? "✓ " + AppTexts.T("Instalado") : AppTexts.T("Não encontrado")), () => { _emuView = "emu:" + e.Id; Rebuild(0); });
        }

        var set = Cfg.RomFolders.Count;
        AddRow("Pastas de ROMs por plataforma", "A pasta das ROMs de cada console (NES, SNES, PlayStation, GameCube...) e o emulador que abre cada uma.",
            Text(string.Format(AppTexts.T("{0} de {1} com pasta"), set, Platforms.All.Count)), () => { _emuView = "plats"; Rebuild(0); });
    }

    /// <summary>The submenu with every platform and its ROM folder.</summary>
    private void BuildPlatformList()
    {
        foreach (var p in Platforms.All)
        {
            var folder = Cfg.RomFolders.FirstOrDefault(f => f.Platform == p.Key);
            var count = _all.Count(c => c.Game.Source == EmulatorProvider.ProviderName && c.Game.Platform == p.Key);
            string sub, right;
            if (folder is null) { sub = "Escolha a pasta onde estão as ROMs desta plataforma."; right = "Sem pasta"; }
            else
            {
                var found = EmulatorProvider.Resolve(folder, Cfg.Emulators);
                sub = folder.Folder + (count > 0 ? $"  ·  {count} " + AppTexts.T("jogos") : "");
                right = found is { } f ? f.Emulator.Name + (f.Core is null ? "" : " · " + f.Core) : "Sem emulador";
            }
            AddRow(p.Name, sub, Text(right), () => { _emuView = "plat:" + p.Key; Rebuild(0); });
        }
        AddRow("Voltar", null, null, () => { _emuView = null; Rebuild(0); });
    }

    private void AddEmulator(string path)
    {
        var esde = EsdeInstall.IsEsde(path);
        var full = Path.GetFullPath(path);
        var known = esde || RetroArch.IsRetroArch(path) ? null : Standalone.Identify(path);
        if (Cfg.Emulators.Any(e => string.Equals(e.ExePath, full, StringComparison.OrdinalIgnoreCase))) { Say("Esse emulador já está na lista."); Rebuild(_rowIndex); return; }
        var custom = !esde && known is null && !RetroArch.IsRetroArch(path);
        Cfg.Emulators.Add(new EmulatorEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = esde ? "ESDE" : known is not null ? "Standalone" : custom ? "Custom" : "RetroArch",
            Name = esde ? "ES-DE" : known?.Name ?? (custom ? Path.GetFileNameWithoutExtension(full) : "RetroArch"),
            ExePath = full,
            Profile = known?.Id,
            Args = custom ? Standalone.Presets[0] : null,
        });
        App.Store.Save(Cfg);
        if (known is not null) Say(string.Format(AppTexts.T("{0} adicionado. Escolha a pasta de ROMs das plataformas dele."), known.Name));
        else if (custom) Say("Emulador personalizado adicionado. Em cada plataforma, escolha-o como emulador; aqui você ajusta os argumentos.");
        else if (esde) Say("ES-DE adicionado. Lendo as plataformas e as pastas de ROMs dele…");
        else Say(RetroArch.InstalledCores(full).Count == 0 ? "RetroArch adicionado, mas não achei núcleos na pasta \"cores\". Baixe-os dentro do RetroArch." : string.Format(AppTexts.T("RetroArch adicionado, com {0} núcleos."), RetroArch.InstalledCores(full).Count));
        ApplyTabVisibility();
        Rebuild(_rowIndex);
        RefreshEmulatorGamesSoon();
    }

    private void BuildEmulator(EmulatorEntry e)
    {
        var present = File.Exists(e.ExePath);
        AddRow(e.Name, e.ExePath + (present ? "" : "  ·  " + AppTexts.T("o arquivo não está mais nesse caminho; remova e adicione de novo")), Text(present ? "✓ " + AppTexts.T("Instalado") : AppTexts.T("Não encontrado")), null);
        if (e.Kind == "ESDE")
        {
            var n = EmulatorProvider.EsdeSystems.TryGetValue(e.Id, out var systems) ? systems.Count : 0;
            AddRow("Plataformas do ES-DE", "As plataformas que têm jogos nas pastas de ROMs do ES-DE, e o emulador que abre cada uma.", Text(n.ToString()), () => { _emuView = "esde:" + e.Id; Rebuild(0); });
        }
        if (e.Kind is "Standalone" or "Custom")
        {
            var def = Standalone.ById(e.Profile);
            var shown = e.Args is { Length: > 0 } ? e.Args : def?.Args ?? Standalone.Presets[0];
            AddRow("Argumentos", "Como o programa recebe a ROM ({rom} é o arquivo do jogo). Aperte para trocar; opções extras de cada jogo ficam em \"Opções de inicialização\" dele.", Text(shown), () =>
            {
                var options = new List<string?>();
                if (def is not null) options.Add(null); // the default of the known emulator
                options.AddRange(Standalone.Presets.Where(p => p != def?.Args));
                var i = options.FindIndex(x => x == (e.Args is { Length: > 0 } ? e.Args : null));
                e.Args = options[(i + 1) % options.Count];
                App.Store.Save(Cfg);
                Rebuild(_rowIndex);
                RefreshEmulatorGamesSoon();
            });
            if (def is not null) AddRow("Abre", string.Join(", ", def.Platforms.Select(k => Platforms.Find(k)?.Name ?? k)), null, null);
        }
        AddRow("Remover da lista", "Os jogos que ele abre saem do launcher. Nada é apagado do disco.", null, () =>
        {
            Cfg.Emulators.Remove(e);
            EmulatorProvider.EsdeSystems.TryRemove(e.Id, out _);
            foreach (var f in Cfg.RomFolders.Where(f => f.EmulatorId == e.Id)) { f.EmulatorId = null; f.Core = null; }
            App.Store.Save(Cfg);
            _emuView = null;
            ApplyTabVisibility();
            Rebuild(0);
            RefreshEmulatorGamesSoon();
        });
        AddRow("Voltar", null, null, () => { _emuView = null; Rebuild(0); });
    }

    private void BuildEsdeSystems(EmulatorEntry e)
    {
        if (!EmulatorProvider.EsdeSystems.TryGetValue(e.Id, out var systems) || systems.Count == 0)
            AddRow("Nenhuma plataforma com jogos", "O launcher lê as pastas de ROMs configuradas no ES-DE. Se esta lista está vazia, abra o ES-DE uma vez para ele criar as pastas, ponha as ROMs nelas e volte aqui.", null, null);
        foreach (var s in systems ?? Array.Empty<EsdeSystemInfo>())
        {
            var sys = s;
            var right = sys.Off ? "Desligado" : sys.Chosen is null ? "Sem emulador" : sys.Chosen.Length == 0 ? "Padrão" : sys.Chosen;
            AddRow(sys.FullName, sys.Folder + $"  ·  {sys.Count} " + AppTexts.T("jogos"), Text(right), () =>
            {
                // the choices in turn: each command that can run, then "off"
                var options = sys.Available.Select(x => (string?)x).ToList();
                options.Add(null);
                var now = sys.Off ? options.Count - 1 : Math.Max(0, options.FindIndex(x => x == sys.Chosen));
                var next = options[(now + 1) % options.Count];
                Cfg.EsdeChoices[sys.Name] = next ?? "";
                App.Store.Save(Cfg);
                var list = EmulatorProvider.EsdeSystems[e.Id].ToList();
                var at = list.FindIndex(x => x.Name == sys.Name);
                if (at >= 0) list[at] = sys with { Off = next is null, Chosen = next ?? sys.Chosen };
                EmulatorProvider.EsdeSystems[e.Id] = list;
                Rebuild(_rowIndex);
                RefreshEmulatorGamesSoon();
            });
        }
        AddRow("Voltar", null, null, () => { _emuView = "emu:" + e.Id; Rebuild(0); });
    }

    private void BuildPlatform(Platform p)
    {
        var folder = Cfg.RomFolders.FirstOrDefault(f => f.Platform == p.Key);
        AddRow("Pasta das ROMs", folder?.Folder ?? "Escolha a pasta onde estão as ROMs. Uma pasta guarda uma plataforma só.", Glyph(""), () =>
            OpenPicker("folder", "Pasta das ROMs: " + p.Name, folder?.Folder, path =>
            {
                var chosen = Path.GetFullPath(path);
                var other = Cfg.RomFolders.FirstOrDefault(f => f.Platform != p.Key && string.Equals(Path.TrimEndingDirectorySeparator(f.Folder), Path.TrimEndingDirectorySeparator(chosen), StringComparison.OrdinalIgnoreCase));
                if (other is not null) { Say("Essa pasta já é de outra plataforma. Uma pasta guarda uma plataforma só."); Rebuild(_rowIndex); return; }
                var entry = Cfg.RomFolders.FirstOrDefault(f => f.Platform == p.Key);
                if (entry is null) Cfg.RomFolders.Add(entry = new RomFolder { Id = Guid.NewGuid().ToString("N"), Platform = p.Key });
                entry.Folder = chosen;
                App.Store.Save(Cfg);
                Rebuild(_rowIndex);
                RefreshEmulatorGamesSoon();
            }));
        if (folder is not null)
        {
            var count = _all.Count(c => c.Game.Source == EmulatorProvider.ProviderName && c.Game.Platform == p.Key);
            AddRow("Jogos encontrados", null, Text(count.ToString()), null);

            var capable = Cfg.Emulators.Where(e => EmulatorProvider.Resolve(new RomFolder { Platform = p.Key, EmulatorId = e.Id }, Cfg.Emulators) is not null).ToList();
            var current = EmulatorProvider.Resolve(folder, Cfg.Emulators);
            if (capable.Count == 0)
                AddRow("Emulador", Cfg.Emulators.Count == 0 ? "Adicione um emulador na lista de emuladores." : "Nenhum emulador cadastrado abre esta plataforma. Adicione um emulador que a abra (Dolphin, PCSX2, Cemu...) ou um personalizado, ou baixe um núcleo no RetroArch.", Text("Nenhum"), null);
            else
                AddRow("Emulador", capable.Count > 1 ? "Aperte para trocar." : null, Text(current?.Emulator.Name ?? "Automático"), () =>
                {
                    var i = capable.FindIndex(x => x.Id == (current?.Emulator.Id ?? ""));
                    folder.EmulatorId = capable[(i + 1) % capable.Count].Id;
                    folder.Core = null;
                    App.Store.Save(Cfg);
                    Rebuild(_rowIndex);
                    RefreshEmulatorGamesSoon();
                });

            if (current is { } found && found.Emulator.Kind == "RetroArch")
            {
                var cores = RetroArch.CoresFor(p, RetroArch.InstalledCores(found.Emulator.ExePath));
                var options = new List<string?> { null };
                options.AddRange(cores);
                var shown = folder.Core is { Length: > 0 } && cores.Contains(folder.Core, StringComparer.OrdinalIgnoreCase) ? folder.Core : null;
                AddRow("Núcleo", "Automático usa o melhor núcleo instalado para esta plataforma. Aperte para escolher outro.", Text(shown ?? (AppTexts.T("Automático") + " (" + found.Core + ")")), () =>
                {
                    var i = options.FindIndex(x => string.Equals(x, shown, StringComparison.OrdinalIgnoreCase));
                    folder.Core = options[(i + 1) % options.Count];
                    App.Store.Save(Cfg);
                    Rebuild(_rowIndex);
                    RefreshEmulatorGamesSoon();
                });
            }

            AddRow("Remover a pasta", "Os jogos desta plataforma saem do launcher. Nada é apagado do disco.", null, () =>
            {
                Cfg.RomFolders.Remove(folder);
                App.Store.Save(Cfg);
                _emuView = "plats";
                Rebuild(0);
                RefreshEmulatorGamesSoon();
            });
        }
        AddRow("Voltar", null, null, () => { _emuView = "plats"; Rebuild(0); });
    }
}
