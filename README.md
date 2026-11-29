<p align="center"><img src="assets/banner.png" alt="XenonLauncher" width="600"></p>

# XenonLauncher

Launcher de jogos para Windows em tela cheia, feito para o controle, com o visual do aplicativo Xbox em tela cheia do Windows: fundo escuro com brilho verde no topo, barra de ícones, cartões arredondados e anel branco no item selecionado. Reúne Steam, Epic Games e GOG numa só biblioteca. Não usa logotipos nem marcas da Xbox.

![Tela inicial do XenonLauncher](docs/inicio.png)

## Recursos

- **Início:** cartão grande "Voltar a jogar" com o último jogo, lista "Jogue a seguir" e a fileira "Recentes". **LB/RB** passam pelas páginas do menu do topo.
- **Biblioteca:** abas **Instalado**, **Jogados recentemente** (agrupados por "Última semana" e "Mais antigo"), **Favoritos**, **Steam**, **Epic**, **GOG**, **Adicionados** e **Aplicativos**. Filtro por loja e ordem (jogado pela última vez, alfabética, tamanho). A grade carrega em blocos, então continua rápida com centenas de jogos.
- **Pesquisa:** ícone de lupa no menu do topo (entre Biblioteca e Loja) ou botão **Y**. Procura em todas as lojas, instalados ou não, ignorando maiúsculas e acentos, com um **teclado na tela** no visual do Xenon (A digita, X apaga, Y espaço, RT maiúsculas, B fecha). De qualquer aba da pesquisa, apertar para baixo leva à barra.
- **Loja:** página com dados públicos da Steam: **Navegar** (destaques e sugestões), **Ofertas** e **Lista de desejos**. Os cartões abrem o jogo no cliente Steam; a compra nunca acontece no launcher.
- **Amigos:** quem está jogando agora, amigos online (abre a conversa na Steam) e a atividade das últimas duas semanas. Precisa da chave da API Web da Steam.
- **Aplicativos:** Steam, Epic e GOG Galaxy (se instalados), Discord, Explorador de Arquivos, Edge, Microsoft Store, Configurações, AMD Adrenalin e NVIDIA App (só os que existem no PC), além de programas e sites salvos.
- **Adicionados:** jogos fora das lojas. "Adicionar jogo" escolhe o .exe; na página do jogo dá para removê-lo da lista (os arquivos não são apagados).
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
- **Animações leves** ao trocar de página ou aba e ao abrir a página de um jogo, e **efeitos sonoros** suaves de navegação (mover, confirmar, voltar, trocar de aba, abrir).
- **Configurações:** *Sistema* (relógio de 12 horas, pasta de dados, limpar cache, status do Modo Xbox, versão), *Interface* (relógio, dicas dos botões, jogos não instalados, jogos ocultos, preto puro para OLED, ordem da biblioteca) e *Integrações* (Steam, chave da API da Steam, chave do SteamGridDB, login da Epic e da GOG).
- **Qualquer tela:** a interface se ajusta sozinha ao tamanho da tela, de um notebook pequeno a uma TV 4K, mantendo as proporções.
- **Dicas dos botões do Xbox** no canto da tela, que mudam conforme a tela.
- **Modo Xbox:** o XenonLauncher aparece em *Configurações > Jogos > Experiência de tela cheia* do Windows 11 e pode ser a tela inicial do console.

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

Teclado: setas, Enter, Esc, F (favoritar), P (jogar), F5 (atualizar), PageUp/PageDown (trocar de aba), F9 (energia).

## Código aberto e privacidade

O XenonLauncher é software livre sob a licença MIT (arquivo `LICENSE`): qualquer pessoa pode ler, auditar, copiar e modificar o código. Ele só lê as pastas das lojas neste computador e fala com Steam, Epic, GOG e SteamGridDB para listar jogos e baixar capas. Suas senhas nunca passam pelo launcher (o login abre a página oficial da loja numa janela do Edge WebView2) e as chaves e sessões ficam criptografadas com o Windows (DPAPI) em `%AppData%\XenonLauncher`.

## Instalação

Cada versão publicada no GitHub (aba **Releases**) traz o instalador `XenonLauncher-Setup-<versão>.exe`: baixe, execute e siga o assistente (não precisa do .NET). O instalador cria os atalhos e, se você deixar marcada a opção **Modo Xbox**, instala uma pequena "ponte" que faz o XenonLauncher aparecer em **Configurações > Jogos > Experiência de tela cheia** do Windows 11. Escolha **XenonLauncher (Modo Xbox)** nessa lista para usá-lo como tela inicial do console. Para isso o Windows pede permissão de administrador na instalação. Dentro do Modo Xbox, o launcher grava `%AppData%\XenonLauncher\xbox-mode.log` para ajudar a achar problemas de foco.

Vinha do ArenaLauncher (nome antigo)? Desinstale-o antes; seus dados são movidos para a pasta nova na primeira abertura.

Para publicar uma versão: `git tag v1.1.0 && git push origin v1.1.0` (ou Actions > Release > Run workflow para gerar só o instalador). O texto da release vem da seção `## v<versão>` do `NOTAS_PROJETOS.md`.

## Como rodar a partir do código

```
dotnet run --project src/XenonLauncher.App
```

Requer Windows 10/11 e o .NET 8 SDK. Se algo falhar ao abrir, o launcher grava `crash.log` em `%AppData%\XenonLauncher`.

## Estrutura

- `src/XenonLauncher.Core`: leitura das lojas (Steam, Epic, GOG, manual), contas, downloads da GOG, capas e configurações.
- `src/XenonLauncher.App`: o aplicativo WPF (tema em `Theme.xaml`, tela em `MainWindow.xaml`).
- `src/XenonLauncher.Fse` e `fse/`: ponte e pacote MSIX do Modo Xbox.
- `installer/`: instalador (Inno Setup) e scripts do Modo Xbox.
- `assets/`: logotipo e ícone. Os efeitos sonoros ficam em `src/XenonLauncher.App/Assets/Sounds`.

## Licença

MIT. Veja `LICENSE`.
