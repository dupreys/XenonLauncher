# XenonLauncher: notas

## v0.1.0 (base)
- Projeto novo criado em 2026-11-27, separado do DeckLauncher (que ficou pausado na v1.1.0). Nome provisório.
- `XenonLauncher.Core`: cópia do `DeckLauncher.Core` com namespace `XenonLauncher.Core` e pasta de dados `%AppData%\XenonLauncher`. Ainda contém código que esta versão não usa (login Epic/GOG, downloads, conquistas, atualização).
- `XenonLauncher.App` (WPF, .NET 8): `Theme.xaml` (cores, `NavIcon`, `TabPill`, `ToolButton`, `GameTile`, `GameRow`, `HeroCard`), `MainWindow` (Início e Biblioteca), `GameCard` (+ `ImageLoader`), `LibraryService` (lê Steam/Epic/GOG/manual e baixa capas por nome via Steam), `Gamepad.cs` (copiado do DeckLauncher).
- Navegação: foco direcional do WPF (`MoveFocus`) para teclado e controle; A = clique; B = voltar; Y = favoritar; X = atualizar; LB/RB = abas.
- Filtro e ordem da Biblioteca ciclam a cada A (sem menu suspenso ainda).
- Não foi compilado nem testado (sem compilador neste ambiente): o primeiro `dotnet build` no Windows pode apontar erros pequenos.
- Sem testes unitários ainda e sem instalador/release; só `.github/workflows/build.yml` (compila).

## v0.2.0
- Sino de notificações (novos jogos, capas atualizadas) com abas Não lidas/Todos; salvo em %AppData%\XenonLauncher\notifications.json.
- Foto de perfil abre painel com foto e wallpaper do perfil Steam (públicos), estatísticas e atalhos. Sem wallpaper público, usa a arte do último jogo.

## v0.3.0
- Tela do jogo (A em qualquer jogo): fundo em tela cheia, título, desenvolvedora/gêneros, descrição, Jogar, favoritar, loja, cartão de informações e Galeria (prints oficiais da Steam; sem internet usa as imagens locais). Start (ou P) abre o jogo direto.

## v0.5.0
- Configurações (foto de perfil > Configurações): Sistema, Interface e Integrações (Steam API key, SteamGridDB key, login Epic e GOG por código colado).
- Ícone do Select nas dicas agora é o botão "view" do Xbox.
- A biblioteca sincronizada da Epic/GOG é guardada nas configurações, mas ainda não aparece nas listas (só jogos instalados).

## v0.5.2
- Chaves (Steam API e SteamGridDB): linha "Colar a chave" clara, com passo a passo e botão "Colar".
- Login Epic/GOG igual ao DeckLauncher: página de login dentro de uma janela (WebView2) com teclado para o controle; o código é lido sozinho. Se o WebView2 não abrir, cai para o navegador com "Colar o código".

## v0.6.0
- Modo Xbox: ponte (`src/XenonLauncher.Fse`) + pacote MSIX assinado (`fse/`), igual ao DeckLauncher. O XenonLauncher aparece em Configurações > Jogos > Experiência de tela cheia; aberto com `--xbox` grava `xbox-mode.log`.
- Instalador (Inno Setup, `installer/XenonLauncher.iss`) e workflow `release.yml`: ao enviar uma tag `v*` o GitHub gera `XenonLauncher-Setup-<versão>.exe` e publica na Release.
- Configurações > Sistema mostra se o Modo Xbox está ativo.

## v0.7.0
- Jogos não instalados da Steam, Epic e GOG, em abas na Biblioteca (Steam / Epic / GOG, a da GOG aparece com conta conectada ou jogos instalados). Em cada aba vêm primeiro os instalados e depois os da conta, esmaecidos.
- Instalar (botão A, página do jogo ou Start): Steam abre `steam://install` (a Steam pede o disco); GOG baixa direto para `Games\GOG\<jogo>` (com instalador offline e Galaxy/loja como alternativa); Epic abre o Epic Games Launcher e avisa no sino quando terminar.
- Configurações > Interface: "Mostrar jogos não instalados". As bibliotecas Epic/GOG são relidas a cada 6 horas.

## v0.7.1
- Corrigido: o primeiro jogo da grade da Biblioteca (aumentado pelo foco) era cortado no topo e na esquerda; a grade ganhou mais folga.

## v0.7.2
- Desempenho: a grade da Biblioteca mostra os jogos em blocos de 36 e carrega mais ao chegar perto do fim (antes criava centenas de blocos de uma vez ao trocar de aba).
- A lista só é refeita quando muda de verdade, e o foco do controle é devolvido ao mesmo jogo quando uma atualização em segundo plano termina (antes o foco se perdia e o controle "parava" de descer).

## v0.7.3
- Corrigido o erro de compilação da v0.7.2 (IsDescendantOf).

## v0.7.4
- Corrigido: ao subir na grade da Biblioteca o jogo em foco ficava colado no topo e o recorte era cortado. A grade agora rola deixando folga em volta do jogo.

## v0.7.5
- Início: sino redesenhado (não corta mais) no lugar do ícone de controle; capas da seção "Jogue a seguir" agora são quadrados arredondados preenchidos, como nas outras listas.

## v0.7.6
- Corrigido o sino cortado: o botão ignorava o preenchimento e deixava só 14 px para o ícone.

## v0.7.7
- Configurações > Integrações mais enxuta: cada chave (Steam API, SteamGridDB) tem uma linha com o status e "A para colar", mais o link do site (e "Remover" só se houver chave). Epic e GOG conectadas: a linha da conta sincroniza ao apertar A, e há só "Desconectar".

## v0.7.8
- Corrigido o relógio de 12 horas: em português o marcador AM/PM vinha vazio, então não parecia mudar. Agora mostra "3:20 PM" (e 24 horas como "15:20").

## v0.8.0
- Novo nome: **XenonLauncher** (antes ArenaLauncher). Namespaces, projetos, instalador (`XenonLauncher-Setup-<versão>.exe`, novo AppId), pacote do Modo Xbox (`XenonLauncherFSE`) e workflows renomeados.
- Novo logotipo (`assets/`: `icon.svg`, `logo.png`, `banner.png`) e ícone do aplicativo (`xenon.ico`) no executável, na janela, no instalador e nos ladrilhos do Modo Xbox.
- A pasta de dados `%AppData%\ArenaLauncher` é movida para `%AppData%\XenonLauncher` na primeira abertura (configurações e chaves são mantidas).
- Se você já tinha o ArenaLauncher instalado, desinstale-o antes (e remova o pacote "ArenaLauncher (Modo Xbox)" se existir): o Xenon é um programa novo para o Windows.

## v1.0.0
- Primeira versão pública do XenonLauncher: launcher de jogos em tela cheia, feito para o controle, com o visual do aplicativo Xbox do Windows.
- Início e Biblioteca (Instalado, Jogados recentemente, Favoritos, Steam, Epic, GOG) com os jogos não instalados da sua conta e instalação pela Steam, Epic e GOG.
- Página do jogo, sino de notificações, perfil com foto e plano de fundo da Steam, menu de energia (Select) e dicas dos botões do Xbox.
- Configurações (Sistema, Interface, Integrações): chave da API da Steam, SteamGridDB e login da Epic e da GOG.
- Modo Xbox (Experiência de Tela Cheia do Windows 11) incluído no instalador.
- Código aberto sob a licença MIT.
