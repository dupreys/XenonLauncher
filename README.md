<p align="center"><img src="assets/banner.png" alt="XenonLauncher" width="600"></p>

# XenonLauncher

Launcher de jogos para Windows em tela cheia, feito para o controle, com o visual do aplicativo Xbox em tela cheia do Windows: fundo escuro com brilho verde no topo, barra de ícones, cartões arredondados e anel branco no item selecionado. Reúne Steam, Epic Games e GOG numa só biblioteca. Não usa logotipos nem marcas da Xbox.

![Tela inicial do XenonLauncher](docs/inicio.png)

## Recursos

- **Início:** cartão grande "Voltar a jogar" com o último jogo, lista "Jogue a seguir" e a fileira "Recentes". **LB/RB** passam pelas páginas do menu do topo.
- **Biblioteca:** abas **Instalado**, **Jogados recentemente** (agrupados por "Última semana" e "Mais antigo"), **Favoritos**, **Steam**, **Epic**, **GOG**, **Adicionados** e **Aplicativos**. Filtro por loja e ordem (jogado pela última vez, alfabética, tamanho). A grade carrega em blocos, então continua rápida com centenas de jogos.
- **Pesquisa:** ícone de lupa no menu do topo (entre Biblioteca e Loja) ou botão **Y**. Procura em todas as lojas, instalados ou não, ignorando maiúsculas e acentos, com um **teclado na tela** no visual do Xenon (A digita, X apaga, Y espaço, RT maiúsculas, B fecha). De qualquer aba da pesquisa, apertar para baixo leva à barra.
- **Loja:** página com dados públicos da Steam: **Navegar** (lançamentos populares), **Ofertas** (descontos e um atalho para os eventos e promoções da Steam) e **Lista de desejos**. As imagens são as mesmas da página do jogo na loja, nítidas e em cache (a segunda visita é instantânea; a Lista de desejos abre na hora com a lista da última visita). Os cartões abrem o jogo no cliente Steam; a compra nunca acontece no launcher.
- **Amigos:** quem está jogando agora, amigos online e a atividade das últimas duas semanas. Abre rápido: mostra a lista da última visita na hora, atualiza em seguida e carrega a atividade em segundo plano (o launcher também pré-carrega tudo ao abrir). Precisa da chave da API Web da Steam.
  - **Chat:** **A** em um amigo online abre a conversa da Steam **em tela cheia**, com o **teclado do launcher** embaixo para digitar com o controle (ou clicando com o mouse/analógico). Direcionais movem, **A** digita, **X** apaga, **Y** espaço, **RT** maiúsculas, **Menu** oculta/mostra o teclado e **B** fecha o chat e volta ao launcher. O launcher nunca entra na sua conta nem envia nada sozinho.
- **Áudio** (botão ao lado do perfil): barra de volume (◀ ▶ ajustam, **A** silencia), escolha da saída de áudio (alto-falantes, fones, TV) e atalho **Conectar fone sem fio**, que abre o Bluetooth do Windows para parear; depois de conectado, o fone aparece na lista de saídas.
- **Rede** (botão ao lado do perfil): mostra **Conexão cabeada** quando há cabo e lista as redes **Wi-Fi** com o sinal, para **conectar ou desconectar** (**A**). Redes protegidas novas pedem a senha na lista de redes do próprio Windows; o launcher não guarda senhas de Wi-Fi.
- **Modo desktop:** além da tela cheia, o XenonLauncher abre em janela, no estilo do Explorador de Arquivos do Windows 11. **F11** alterna entre os dois modos, e em Configurações > Interface dá para escolher com qual abrir. No Modo Xbox o launcher continua sempre em tela cheia.
  - **Visual:** painel de navegação à esquerda, lista ordenável no meio (clique em Nome, Loja, Tempo de jogo ou Último jogo) e painel de detalhes à direita com a **capa vertical**, Jogar/Parar, favoritar e atalhos para a loja e a pasta do jogo. Segue o tema claro/escuro, a cor de destaque e o fundo Mica do Windows 11, com barra de rolagem fina no estilo do sistema. Abre em **Instalados**.
  - **Loja da Steam:** Navegar, Ofertas e Lista de desejos em blocos que preenchem a largura da janela; clicar abre o jogo na Steam.
  - **Amigos:** quem está jogando, atividade das últimas duas semanas e amigos online; clicar num amigo abre a conversa na Steam.
  - **Conquistas** (Steam e Epic): progresso, filtros (todas, desbloqueadas, bloqueadas), ícone, descrição, data e raridade de cada uma. Os jogos com mais conquistas ficam no topo, com o total ("12/50 conquistas") em cada jogo; a contagem é lida em segundo plano e guardada em cache.
  - **Adicionados por mim:** botão **Adicionar jogo** na barra de cima para incluir um .exe.
  - **Configurações** (engrenagem na barra de cima): **tema** (automático, claro ou escuro), iniciar com o Windows (e começar na bandeja), manter na bandeja ao fechar, modo de início, mostrar jogos não instalados, limpar o cache de imagens da Loja e as capas baixadas (mostra o tamanho de cada um) e abrir a pasta de dados.
  - **Bandeja do sistema:** o **X da janela não fecha o programa**: ele fica na bandeja, e para sair de vez é só clicar com o botão direito no ícone e escolher **Sair** (também dá para voltar à tela cheia por ali). Abrir o launcher de novo traz a janela já aberta para a frente.
  - **Miniaturas rápidas:** as capas da lista ficam salvas no disco e na memória, então a lista abre pronta, inclusive ao trocar entre os modos.
  - **Ainda só na tela cheia:** Áudio, Rede, Downloads, instalação direta e opções do jogo.
- **Cache de imagens da Loja:** limpo automaticamente: imagens que saíram das listas da Steam e não são usadas há um dia são apagadas, com limite de 200 MB.
- **Aplicativos:** Steam, Epic e GOG Galaxy (se instalados), Discord, Explorador de Arquivos, Edge, Microsoft Store, Configurações, AMD Adrenalin e NVIDIA App (só os que existem no PC), além de programas e sites salvos.
- **Adicionados:** jogos fora das lojas. "Adicionar jogo" escolhe o .exe (nos dois modos); na página do jogo dá para removê-lo da lista (os arquivos não são apagados).
- **Jogos não instalados:** as abas das lojas mostram também os jogos da sua conta que ainda não estão no computador (esmaecidos). Ao instalar:
  - **Steam:** abre a instalação na Steam, que pede o disco.
  - **GOG:** baixa direto para `Games\GOG\<jogo>` (com instalador offline, GOG Galaxy ou a página da loja como alternativa).
  - **Epic:** abre o Epic Games Launcher e avisa no sino quando terminar.
- **Capas e wallpapers automáticos:** baixados por loja, em ordem (Steam, Epic, GOG e por último os adicionados), com SteamGridDB quando há chave. O sino mostra o andamento.
- **Página do jogo:** **A** abre os detalhes (desenvolvedora, descrição, gêneros, tempo de jogo, jogadores agora, galeria de imagens); **Start** abre o jogo direto. Ao apertar Jogar abre a caixa "Abrindo em 5 segundos", com botão para cancelar. O botão verde acompanha o jogo: **Jogar**, depois **Iniciando…** e, quando o jogo abre, **Parar** (fecha o jogo).
- **Opções do jogo** (engrenagem ao lado de Jogar): editar o nome, trocar capa e wallpaper pelo SteamGridDB, ver conquistas (Steam e Epic), restaurar a arte original e ocultar o jogo (volta em Configurações > Interface).
- **Downloads:** um botão ao lado da foto de perfil mostra o andamento enquanto há download, e o perfil tem a opção **Downloads** com a lista completa. Na GOG dá para **pausar, retomar e cancelar**; para Steam e Epic o launcher acompanha o andamento e oferece um atalho para abrir a loja, onde se pausa ou cancela.
- **Desinstalar:** botão na página do jogo (Steam, Epic e GOG).
- **Sino de notificações:** jogos novos, capas e wallpapers, e instalações concluídas.
- **Perfil:** foto e plano de fundo da sua conta Steam, estatísticas, atualizar a biblioteca e Configurações.
- **Menu de energia (Select):** suspender, reiniciar, desligar e sair do launcher.
- **Travar o mouse:** em Configurações > Interface, esconde o cursor e ignora o mouse (só controle e teclado). Quando um jogo aberto pelo launcher fecha, o launcher volta para a frente.
- **Animações leves** ao trocar de página ou aba, ao passar de um jogo para outro (o cartão selecionado cresce suavemente), ao abrir a página de um jogo e os painéis de Perfil, Notificações, Áudio, Rede, Downloads e Energia, e **efeitos sonoros** suaves de navegação (mover, confirmar, voltar, trocar de aba, abrir).
- **Configurações:** *Sistema* (relógio de 12 horas, pasta de dados, limpar cache, status do Modo Xbox, versão), *Interface* (relógio, dicas dos botões, jogos não instalados, jogos ocultos, preto puro para OLED, ordem da biblioteca) e *Integrações* (Steam, chave da API da Steam, chave do SteamGridDB, login da Epic e da GOG).
- **Qualquer tela:** a interface se ajusta sozinha ao tamanho da tela, de um notebook pequeno a uma TV 4K, mantendo as proporções.
- **Dicas dos botões do Xbox** no canto da tela, que mudam conforme a tela.
- **Modo Xbox:** o XenonLauncher aparece em *Configurações > Jogos > Experiência de tela cheia* do Windows 11 e pode ser a tela inicial do console.

## Novidades da 1.3.0

- **Modo desktop** no estilo do Explorador de Arquivos do Windows 11, com tema claro/escuro, janela de configurações e bandeja do sistema.
- **Loja, Amigos e Conquistas** também no modo desktop, e botão **Adicionar jogo** para jogos fora das lojas.
- **Loja e Amigos mais rápidos**, com cache em disco e pré-carga ao abrir.
- **Chat da Steam em tela cheia** com o teclado do launcher (controle ou mouse).
- Novos botões **Áudio** e **Rede** (volume, saída de áudio, fones sem fio, cabo e Wi-Fi).
- **Animações** no cartão selecionado e nos painéis; a seleção não é mais cortada na Loja.
- Miniaturas da biblioteca guardadas em cache, sem capas em branco ao trocar de modo.

## Controles

| Controle | Ação |
| --- | --- |
| Direcionais | Mover |
| **A** | Confirmar / abrir detalhes |
| **B** | Voltar |
| **X** | Favoritar |
| **Y** | Pesquisar (abre o teclado na tela) |
| **LB / RB** | Trocar de aba (ou de página, na tela inicial) |
| **Start** | Jogar |
| **Select** | Menu de energia |

Teclado: setas, Enter, Esc, F (favoritar), P (jogar), F5 (atualizar), PageUp/PageDown (trocar de aba), F9 (energia), F11 (alternar entre tela cheia e desktop). No modo desktop: Ctrl+F pesquisa, setas e Enter navegam e jogam, e F5 atualiza a biblioteca ou a página aberta (Loja, Amigos, Conquistas).

## Código aberto e privacidade

O XenonLauncher é software livre sob a licença MIT (arquivo `LICENSE`): qualquer pessoa pode ler, auditar, copiar e modificar o código. Ele só lê as pastas das lojas neste computador e fala com Steam, Epic, GOG e SteamGridDB para listar jogos e baixar capas. Suas senhas nunca passam pelo launcher (o login abre a página oficial da loja numa janela do Edge WebView2) e as chaves e sessões ficam criptografadas com o Windows (DPAPI) em `%AppData%\XenonLauncher`.

## Instalação

Cada versão publicada no GitHub (aba **Releases**) traz o instalador `XenonLauncher-Setup-<versão>.exe`: baixe, execute e siga o assistente (não precisa do .NET). O instalador cria os atalhos e, se você deixar marcada a opção **Modo Xbox**, instala uma pequena "ponte" que faz o XenonLauncher aparecer em **Configurações > Jogos > Experiência de tela cheia** do Windows 11. Escolha **XenonLauncher (Modo Xbox)** nessa lista para usá-lo como tela inicial do console. Para isso o Windows pede permissão de administrador na instalação. Dentro do Modo Xbox, o launcher grava `%AppData%\XenonLauncher\xbox-mode.log` para ajudar a achar problemas de foco.

Vinha do ArenaLauncher (nome antigo)? Desinstale-o antes; seus dados são movidos para a pasta nova na primeira abertura.

Para publicar uma versão: `git tag v1.3.0 && git push origin v1.3.0` (ou Actions > Release > Run workflow para gerar só o instalador). O texto da release vem da seção `## v<versão>` do `NOTAS_PROJETOS.md`.

## Como rodar a partir do código

```
dotnet run --project src/XenonLauncher.App
```

Requer Windows 10/11 e o .NET 8 SDK (a primeira execução baixa o pacote NAudio, usado para o volume e a saída de áudio). Se algo falhar ao abrir, o launcher grava `crash.log` em `%AppData%\XenonLauncher`.

## Estrutura

- `src/XenonLauncher.Core`: leitura das lojas (Steam, Epic, GOG, manual), contas, downloads da GOG, capas e configurações.
- `src/XenonLauncher.App`: o aplicativo WPF (tema em `Theme.xaml`, tela cheia em `MainWindow.xaml`, modo desktop em `DesktopWindow.xaml` e arquivos `Desktop*.cs`).
- `src/XenonLauncher.Fse` e `fse/`: ponte e pacote MSIX do Modo Xbox.
- `installer/`: instalador (Inno Setup) e scripts do Modo Xbox.
- `assets/`: logotipo e ícone. Os efeitos sonoros ficam em `src/XenonLauncher.App/Assets/Sounds`.

## Licença

MIT. Veja `LICENSE`.
