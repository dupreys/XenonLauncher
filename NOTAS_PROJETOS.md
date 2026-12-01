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

## v1.1.0
- Downloads: botão no topo, ao lado da foto de perfil, mostra o andamento (percentual, ou a quantidade se houver mais de um). O aviso de porcentagem que aparecia no rodapé foi removido.
- Perfil > Downloads: lista com barra de progresso, tamanho e estado de cada download. GOG (feito pelo launcher): Pausar, Retomar e Cancelar. Steam e Epic: o launcher acompanha e tem atalho para abrir a loja, onde se pausa ou cancela (as lojas não permitem controlar isso por fora).

- Capas e planos de fundo da GOG (e de qualquer jogo sem imagem) agora são baixados automaticamente também para os jogos não instalados, como já acontecia com Steam e Epic: capa da Steam achada pelo nome, SteamGridDB (se houver chave) e captura de tela da Steam como fundo.
- Ao terminar de instalar (Steam, Epic ou GOG), a página do jogo aberta troca na hora de "Instalar" para "Jogar".
- Novo botão **Desinstalar** na página do jogo (Steam, Epic e GOG), com confirmação ao apertar duas vezes. Steam: abre a janela de desinstalação dela. GOG: jogos instalados pelo launcher têm a pasta apagada; os demais abrem o desinstalador do jogo. Epic: abre o Epic Games Launcher na biblioteca (não há link direto). Depois de desinstalar, o jogo volta para a aba da loja e a página vira "Instalar".
- Corrigido: o download da GOG saía da lista só depois de baixar capas; agora sai assim que os arquivos terminam. A lista da biblioteca não espera mais o download de imagens, então "Instalar" vira "Jogar" na hora.
- Corrigido: ao abrir um painel do topo (sino, perfil, downloads), a barra de cima agora escurece junto com o resto da tela.
- Capas e fundos da GOG: agora vêm primeiro da Steam (pelo nome) e do SteamGridDB, como na Steam e na Epic; a imagem da própria GOG (cortada) só é usada quando não há outra. Vale para jogos instalados e não instalados.
- Capas e wallpapers agora baixam por loja, em ordem: Steam, depois Epic, depois GOG (e por último os jogos adicionados), em vez de tudo de uma vez.
- Notificação no sino: card "Baixando capas e wallpapers" com barra de progresso, andamento por loja e ponto no sino enquanto baixa.
- Nova aba **Aplicativos** na biblioteca: Steam, Epic e GOG Galaxy (quando instalados) e os mesmos aplicativos do DeckLauncher (Discord, Explorador de Arquivos, Edge, Microsoft Store, Configurações, AMD Adrenalin, NVIDIA App; só aparecem os que existem no PC). Também mostra programas/sites já salvos em `ManualApps`.
- Nova aba **Adicionados**: botão "Adicionar jogo" para escolher o .exe de um jogo fora das lojas; na página do jogo, "Remover da lista" (não apaga os arquivos). As capas vêm do mesmo fluxo automático.
- Ícones de Epic/GOG na aba Aplicativos agora usam o ícone de 256 px de dentro do .exe (antes saíam em baixa qualidade).
- **Opções do jogo** (engrenagem ao lado de Jogar): editar o nome, alterar a capa e o wallpaper pelo SteamGridDB, ver as conquistas (Steam e Epic), restaurar a arte original e ocultar o jogo. Jogos ocultos voltam em Configurações > Interface > "Mostrar jogos ocultos".
- Nova página **Loja** no menu do topo (dados públicos da Steam): Navegar (destaques e sugestões), Ofertas e Lista de desejos. Os cartões abrem a página do jogo no cliente Steam; a compra nunca acontece no launcher.
- Nova página **Amigos** no menu do topo: amigos jogando agora, amigos online (abre a conversa na Steam) e atividade das últimas 2 semanas. Precisa da chave da API Web da Steam.
- **Pesquisa de jogos**: ícone de lupa no menu do topo (entre Biblioteca e Loja) e botão **Y** do controle; procura em todas as lojas, instalados ou não, ignorando maiúsculas e acentos.
- **Teclado na tela** próprio (A digita, X apaga, Y espaço, RT maiúscula, B fecha), também usado ao editar o nome do jogo.
- Botões do controle: **X** agora favorita e **Y** abre a pesquisa (atualizar a biblioteca ficou no F5).
- Pesquisa: de qualquer aba, apertar para baixo vai para a barra de pesquisa (e de novo para baixo vai ao primeiro jogo; para cima volta).
- Tela inicial (e Amigos): LB/RB agora trocam de página na barra do topo (Início, Biblioteca, Pesquisa, Loja, Amigos).
- Efeitos sonoros (Sfx.cs, Assets/Sounds/*.wav, gerados para o Xenon): mover, confirmar, voltar, trocar de aba e abrir painel/detalhes.
- Botão verde da página do jogo acompanha o jogo: **Jogar** → **Iniciando…** (ao apertar) → **Parar** (quando o jogo abre, detectado pelos processos da pasta do jogo). Parar fecha o jogo (pede para fechar e, se não fechar em 3 s, força). Se o launcher não souber a pasta do jogo, o botão fica em Jogar.
- README atualizado com tudo da 1.1.0.
- Ao jogar, abre a caixa **"Abrindo em 5 segundos"** (capa, nome, barra que diminui e botão **Cancelar inicialização**; B também cancela). Ao zerar, o jogo abre.
- Corrigido: o controle travava ao trocar de aba com LB/RB (o item com foco sumia na troca e nada mais respondia). Agora o foco volta sozinho; a navegação também se recupera quando o item focado some, e sair da pesquisa por LB/RB atualiza os ícones do topo.
- Nova opção **Travar o mouse** (Configurações > Interface): esconde o cursor e ignora o mouse, só controle e teclado.
- Quando um jogo aberto pelo launcher é fechado, o launcher volta para a frente.
- Animações leves (Motion.cs): as páginas do menu do topo e as abas da biblioteca entram com um fade curto e um pequeno deslize; a página do jogo abre com fade e um zoom bem pequeno (cerca de 0,2 s, só opacidade e movimento).
- Efeitos sonoros refeitos, mais suaves: tons quase puros, começo arredondado (sem estalo), volume mais baixo.
- Adaptação a qualquer tela: a interface (desenhada para 1920x1080) é escalada por igual conforme o tamanho da janela, de notebook 1366x768 a TV 4K (com ou sem escala do Windows). Telas ultrawide e 4:3 também preenchem sem cortar.
- Revisão geral do código antes de publicar: manipuladores de eventos, nomes do XAML, recursos e usings conferidos.
- Corrigido: ao fechar um jogo que muda a resolução, o launcher voltava com uma faixa branca no topo (janela deslocada). Agora a janela é maximizada de novo ao voltar e quando a resolução da tela muda.
- Corrigido: sobrava um espaço vazio à direita da biblioteca (e dos Aplicativos) em algumas telas. Os blocos agora se ajustam à largura e preenchem a linha por inteiro.

## v1.3.0

**Loja**
- **Navegar** agora mostra os **lançamentos populares** da Steam e **Ofertas** mostra os **descontos**, com um cartão **Eventos e promoções da Steam**. Se a busca da Steam não responder, as abas voltam a mostrar o conteúdo anterior.
- Imagens iguais às da página do jogo na loja (o "header"), nítidas e rápidas: endereço pedido à Steam (no máximo 6 ao mesmo tempo) e guardado em `cache\header-urls.json`; imagens em `cache\store-img`.
- Nomes que apareciam trocados foram corrigidos e as dicas dos botões não ficam mais por cima dos jogos.
- **Lista de desejos** bem mais rápida: abre na hora com a lista da última visita (`cache\wishlist.json`) e é pré-carregada ao abrir o launcher.
- **Limpeza automática do cache de imagens**: apaga do disco o que saiu das listas e não é usado há 1 dia, com teto de 200 MB.

**Amigos**
- Abre bem mais rápido: lista da última visita na hora (`cache\friends.json`), lista nova logo em seguida e atividade carregada em segundo plano, com pré-carga ao abrir o launcher.
- **Chat em tela cheia com teclado do launcher**: ao apertar A em um amigo online, a conversa da Steam abre maximizada e o teclado do launcher aparece embaixo (controle ou clique do mouse/analógico). B fecha o chat e volta ao launcher.

**Áudio e Rede (novos botões ao lado do perfil)**
- **Áudio**: volume, silenciar, escolha da saída de áudio e atalho para parear fones sem fio no Bluetooth do Windows.
- **Rede**: conexão cabeada e redes Wi-Fi para conectar ou desconectar (senha de rede nova digitada na lista de redes do Windows).

**Animações**
- O cartão selecionado cresce suavemente ao passar de um jogo para outro (biblioteca, aplicativos, Loja).
- Os painéis de Perfil, Notificações, Áudio, Rede, Downloads e Energia abrem com fade e subida leve.
- O anel de seleção não é mais cortado nas bordas da Loja e de Amigos, e o título da página reaparece ao voltar ao topo.

**Modo desktop (etapa 1)**
- Novo modo em janela, no estilo do Explorador de Arquivos do Windows 11 (`DesktopWindow.xaml`, `DesktopTheme.cs`, `ModeSwitch.cs`): barra de comandos em cima, painel de navegação à esquerda (Todos os jogos, Instalados, Favoritos, Jogados recentemente e as lojas, com contagem), lista de jogos no meio (clique no cabeçalho ordena por Nome, Loja, Tempo de jogo e Último jogo) e painel de detalhes à direita (imagem, Jogar/Parar, favoritar, abrir a loja, abrir a pasta, desenvolvedora, lançamento, gêneros e descrição). Barra de status com a contagem.
- **Tema** (Configurações do modo desktop): Automático (segue o Windows), Claro ou Escuro; aplica na hora nas janelas abertas. Os números do painel de navegação seguem o tema.
- **Loja e Amigos no modo desktop (etapa 2)** (`DesktopStore.cs`, `StorePictures.cs`; os blocos da Loja se ajustam à largura da janela e preenchem a linha): no painel de navegação, seção "Steam online" com **Loja** (abas Navegar, Ofertas e Lista de desejos, em blocos com a capa de loja, preço e desconto; clicar abre a página do jogo na Steam, a compra é lá) e **Amigos** (quem está jogando, atividade das últimas 2 semanas e amigos online; clicar num amigo abre a conversa no cliente da Steam). Usam os mesmos dados e caches do modo tela cheia (`SteamStore`, `cache\store-img`, `friends.json`, `wishlist.json`) e abrem na hora com o que foi visto na última visita. A chave da API da Steam (para Amigos) continua sendo configurada no modo tela cheia. F5/Atualizar recarrega a página aberta.
- **Conquistas no modo desktop** (`DesktopAchievements.cs`): item "Conquistas" na seção Steam online. À esquerda os jogos da Steam e da Epic (mais jogados primeiro; a caixa de busca filtra); à direita as conquistas do jogo escolhido: barra de progresso, filtros Todas/Desbloqueadas/Bloqueadas, ícone, descrição, data de desbloqueio e raridade. Reaproveita `SteamAchievements` (página pública da comunidade + API Web) e `EpicAchievementsClient`, os mesmos do modo tela cheia; resultado em cache por 30 min. Exige "Detalhes do jogo" público no perfil da Steam. Mostra até 300 conquistas por jogo.
- **Adicionar jogo no modo desktop:** em "Adicionados por mim" aparece o botão **Adicionar jogo** na barra de cima (escolhe o .exe, mesma lista do modo tela cheia, que já tinha o botão na aba Adicionados).
- **Ordem das Conquistas:** os jogos com mais conquistas desbloqueadas ficam no topo, depois os com mais conquistas no total, depois os mais jogados. O launcher lê a contagem de cada jogo da Steam e da Epic em segundo plano (4 por vez, com pausa curta; para sozinho se a Steam disser que o perfil é privado), guarda em `cache\ach-summary.json` (renova a cada 7 dias, ou 30 para jogos sem conquistas) e mostra "12/50 conquistas" em cada jogo da lista.
- **Barra de rolagem** no estilo do Windows 11 (`DesktopScroll.xaml`, usada nas janelas do modo desktop): linha fina e arredondada que engrossa ao passar o mouse, sem setas.
- **Miniaturas:** a lista do modo desktop usa `GameCard.Thumb` (108 px), que começa a carregar sozinha quando a linha lê a propriedade (antes dependia do evento Loaded, que não dispara quando o ListBox recicla linhas: era o que deixava capas em branco). As miniaturas ficam salvas em `%AppData%\XenonLauncher\cache\thumbs` (JPEG pequeno por capa, nome = hash de caminho + data + tamanho) e na memória durante a execução, então trocar entre tela cheia e desktop ou abrir de novo não decodifica tudo outra vez. A leitura tenta 3 vezes se o arquivo ainda estava sendo gravado. "Limpar capas" nas configurações também apaga as miniaturas.
- Visual do Windows 11: segue o tema claro/escuro do sistema, a cor de destaque do Windows, cantos arredondados, fonte Segoe UI Variable e ícones Segoe Fluent; usa o fundo **Mica** no Windows 11 22H2 ou mais novo (nas outras versões, cor sólida).
- Usa a mesma biblioteca do modo tela cheia (mesmas lojas, capas, favoritos e tempo de jogo). Jogar, Iniciando… e Parar funcionam como no modo tela cheia; o launcher volta para a frente quando o jogo fecha.
- **Alternar:** F11 nos dois modos, botão "Tela cheia" no modo desktop e "Modo desktop" no menu de energia (Select). Em Configurações > Interface, **Iniciar no modo** escolhe com qual abrir. No Modo Xbox o launcher continua sempre em tela cheia.
- O modo desktop abre em **Instalados** (primeiro item do painel, antes de Todos os jogos) e o painel de detalhes mostra a **capa vertical** do jogo, como na biblioteca da Steam, em vez do wallpaper largo (só no modo desktop; o modo tela cheia continua igual).
- **Configurações do modo desktop** (ícone de engrenagem na barra de comandos, `DesktopSettingsWindow`): iniciar junto com o Windows (entrada em `HKCU\...\Run` com `--startup`), começar na bandeja, manter na bandeja ao fechar, modo de início, mostrar jogos não instalados, atualizar a biblioteca, **limpar o cache de imagens da Loja**, limpar capas e fundos baixados (com o tamanho de cada um), abrir a pasta de dados e a versão.
- **Bandeja do sistema** (`TrayIcon.cs`): no modo desktop o **X não fecha** o launcher: a janela some e ele continua na bandeja (aviso na primeira vez). Clique no ícone abre; botão direito mostra **Abrir**, **Modo tela cheia** e **Sair**, e só ali o programa fecha de verdade. Desligável em Configurações ("Manter na bandeja ao fechar a janela"). Trocar para tela cheia e o desligamento do Windows fecham normalmente.
- **Uma instância só**: abrir o XenonLauncher de novo traz o que já está rodando para a frente (mesmo escondido na bandeja). O Modo Xbox é exceção.
- Ainda não tem no modo desktop (próximas etapas): Áudio, Rede, Downloads, instalação direta dos jogos, opções do jogo (editar capa/nome) e controle por gamepad.

**Outros**
- Novo pacote NAudio.Wasapi (volume e saída de áudio).
